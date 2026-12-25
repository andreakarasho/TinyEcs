using System.Runtime.CompilerServices;
using TinyEcs.Bevy;
using Stage = TinyEcs.Bevy.Stage;

namespace TinyEcs.Tests;

public sealed class AssetServerTests : IDisposable
{
	private sealed class Note
	{
		public string Text = "";
		public int Thread;
	}

	private sealed class Part;

	private sealed class Kit
	{
		public List<Handle<Part>> Parts = [];
	}

	private readonly string _folder = Directory.CreateTempSubdirectory("tinyecs-assets-").FullName;
	private readonly List<string> _read = [];
	private readonly List<Exception> _errors = [];

	public void Dispose()
	{
		// A test may end while a thread still reads one of its files.
		for (var i = 0; ; i++)
			try
			{
				Directory.Delete(_folder, recursive: true);
				return;
			}
			catch (IOException) when (i < 100)
			{
				Thread.Sleep(20);
			}
	}

	private void Write(string name, string text)
	{
		var path = Path.Combine(_folder, name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
	}

	private Note ReadNote(string path)
	{
		var note = new Note { Text = File.ReadAllText(path), Thread = Environment.CurrentManagedThreadId };
		lock (_read)
			_read.Add(Path.GetFileName(path));
		return note;
	}

	private App NewApp(bool threads = false, int? most = null)
	{
		var app = new App(new World(), threads ? new ThreadedSystemExecutor(2) : new SequentialSystemExecutor());
		app.SetErrorHandler((source, error) =>
		{
			Assert.Equal("AssetServer", source);
			_errors.Add(error);
		});
		app.AddPlugin(new AssetPlugin { FilePath = _folder, MaxPerFrame = most });
		return app.RegisterAssetLoader(ReadNote, "txt", ".md");
	}

	private static AssetServer ServerOf(App app) => app.GetResource<AssetServer>();
	private static Assets<Note> NotesOf(App app) => app.GetResource<Assets<Note>>();
	private static string? TextOf(App app, Handle<Note> handle) => NotesOf(app).TryGet(handle, out var note) ? note.Text : null;

	/// <summary>Frames until nothing is on its way; it fails when that takes long.</summary>
	private static void UpdateUntil(App app, Func<bool> done)
	{
		for (var i = 0; i < 2000 && !done(); i++)
		{
			app.Update();
			Thread.Sleep(5);
		}
		Assert.True(done());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFileIsThereInALaterFrame(bool threads)
	{
		Write("a.txt", "A");
		Write("sub/b.md", "B");
		var app = NewApp(threads);
		var server = ServerOf(app);
		var a = server.Load<Note>("a.txt");
		var b = server.Load<Note>("sub/b.md");

		Assert.NotEqual(default, a);
		Assert.NotEqual(a, b);
		Assert.Equal(LoadState.Loading, server.GetLoadState(a));
		Assert.Null(TextOf(app, a));
		Assert.Equal(0, NotesOf(app).Count);

		UpdateUntil(app, () => server.IsLoaded(a) && server.IsLoaded(b));
		Assert.Equal(("A", "B"), (TextOf(app, a), TextOf(app, b)));
		Assert.Equal(2, NotesOf(app).Count);
		NotesOf(app).TryGet(a, out var note);
		Assert.Equal(threads, note.Thread != Environment.CurrentManagedThreadId);
		Assert.Null(server.GetLoadError(a));
		Assert.Empty(_errors);
	}

	// It is there in Update of the frame, with its event.
	[Fact]
	public void WithoutThreadsAllIsThereInTheNextFrameInOrder()
	{
		for (var i = 0; i < 20; i++)
			Write($"{i}.txt", $"{i}");
		var app = NewApp();
		var handles = new Handle<Note>[20];
		app.AddSystem((Res<AssetServer> server) =>
		{
			for (var i = 0; i < handles.Length; i++)
				handles[i] = server.Value.Load<Note>($"{i}.txt");
		}).InStage(Stage.Startup).Build();
		List<string> seen = [];
		app.AddSystem((EventReader<AssetLoadedEvent<Note>> loaded, Res<Assets<Note>> notes) =>
		{
			foreach (var file in loaded)
			{
				Assert.True(notes.Value.TryGet(file.Handle, out var note));
				Assert.Equal(file.Path, note.Text + ".txt");
				seen.Add(note.Text);
			}
		}).InStage(Stage.Update).Build();

		app.Update();
		Assert.Equal(Enumerable.Range(0, 20).Select(i => $"{i}"), seen);
		Assert.Equal(Enumerable.Range(0, 20).Select(i => $"{i}.txt"), _read);
		app.Update();
		Assert.Equal(20, seen.Count);
	}

	[Fact]
	public void AHandleKnowsItsPath()
	{
		Write("sub/a.txt", "A");
		var app = NewApp();
		var server = ServerOf(app);
		var a = server.Load<Note>(Path.Combine(_folder, "sub", "..", "sub", "a.txt"));
		Assert.Equal("sub/a.txt", server.GetPath(a));
		app.Update();
		Assert.Equal("sub/a.txt", server.GetPath(a));

		var outside = server.Load<Note>("../secret.txt");
		Assert.Equal("../secret.txt", server.GetPath(outside));
		Assert.Null(server.GetPath(NotesOf(app).Add(new Note())));
		Assert.Null(server.GetPath(default(Handle<Note>)));
		server.Unload(a);
		Assert.Null(server.GetPath(a));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TheSameFileIsReadOnce(bool threads)
	{
		Write("sub/a.txt", "A");
		var app = NewApp(threads);
		var server = ServerOf(app);
		var a = server.Load<Note>("sub/a.txt");
		Assert.Equal(a, server.Load<Note>("sub/a.txt"));
		Assert.Equal(a, server.Load<Note>("./sub/../sub/a.txt"));
		Assert.Equal(a, server.Load<Note>(Path.Combine(_folder, "sub", "a.txt")));
		UpdateUntil(app, () => server.IsLoaded(a));
		Assert.Equal(a, server.Load<Note>("sub/a.txt"));
		app.Update();
		Assert.Equal(["a.txt"], _read);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WhatCannotBeLoadedFailsWithAReason(bool threads)
	{
		Write("a.txt", "A");
		Write("a.xyz", "A");
		var app = NewApp(threads);
		app.RegisterAssetLoader<Note>(_ => throw new InvalidDataException("bad"), "bad");
		var server = ServerOf(app);
		var group = new AssetGroup();
		Handle<Note>[] failing = [server.Load<Note>("missing.txt", group), server.Load<Note>("x.bad", group), server.Load<Note>("a.xyz", group), server.Load<Note>("", group), server.Load<Note>("a\0.txt", group),
			server.Load<Note>("a.txt", _ => throw new InvalidOperationException("then"), group)];
		List<AssetLoadFailedEvent<Note>> events = [];
		app.AddSystem((EventReader<AssetLoadFailedEvent<Note>> failed) => events.AddRange(failed.Read())).InStage(Stage.Update).Build();

		UpdateUntil(app, () => group.IsDone);
		app.Update();
		Assert.Equal((6, 0, 6), (group.Count, group.Loaded, group.Failed));
		Assert.All(failing, handle => Assert.Equal(LoadState.Failed, server.GetLoadState(handle)));
		Assert.IsType<FileNotFoundException>(server.GetLoadError(failing[0]));
		Assert.Equal("bad", server.GetLoadError(failing[1])!.Message);
		Assert.Contains("'.xyz'", server.GetLoadError(failing[2])!.Message);
		Assert.Contains("txt, md", server.GetLoadError(failing[2])!.Message);
		Assert.Equal("then", server.GetLoadError(failing[5])!.Message);
		Assert.Equal(6, _errors.Count);
		Assert.Contains(_errors, e => e.Message == "x.bad could not be loaded: bad" && e.InnerException is InvalidDataException);
		Assert.Equal(6, events.Count);
		Assert.Contains(events, e => e.Handle == failing[1] && e.Path == "x.bad" && e.Error.Message == "bad");
		Assert.Equal(0, NotesOf(app).Count);

		// It is not tried again by itself.
		Assert.Equal(failing[0], server.Load<Note>("missing.txt"));
		app.Update();
		Assert.Equal(6, _errors.Count);
		Write("missing.txt", "here");
		Assert.True(server.Unload(failing[0]));
		var again = server.Load<Note>("missing.txt");
		Assert.NotEqual(failing[0], again);
		UpdateUntil(app, () => server.IsLoaded(again));
		Assert.Equal("here", TextOf(app, again));
	}

	[Fact]
	public void APathOutOfTheFolderIsRefused()
	{
		var outside = Path.Combine(Path.GetDirectoryName(_folder)!, Path.GetFileName(_folder) + "-other.txt");
		File.WriteAllText(outside, "no");
		try
		{
			var app = NewApp();
			var server = ServerOf(app);
			foreach (var path in new[] { "../" + Path.GetFileName(outside), outside, "sub/../../" + Path.GetFileName(outside), "..", "." })
			{
				var handle = server.Load<Note>(path);
				app.Update();
				Assert.IsType<UnauthorizedAccessException>(server.GetLoadError(handle));
				Assert.Contains(_folder, server.GetLoadError(handle)!.Message);
			}
			Assert.Empty(_read);
		}
		finally
		{
			File.Delete(outside);
		}
	}

	[Fact]
	public void ATypeWithoutALoaderThrows()
	{
		var e = Assert.Throws<InvalidOperationException>(() => ServerOf(NewApp()).Load<Part>("a.txt"));
		Assert.Contains("no loader for Part", e.Message);
		Assert.Equal(LoadState.NotLoaded, ServerOf(NewApp()).GetLoadState(default(Handle<Part>)));
	}

	[Fact]
	public void UnloadFrees()
	{
		Write("a.txt", "A");
		var app = NewApp();
		var server = ServerOf(app);
		var a = server.Load<Note>("a.txt");
		app.Update();
		Assert.True(server.Unload(a));
		Assert.False(server.Unload(a));
		Assert.Equal(LoadState.NotLoaded, server.GetLoadState(a));

		// Asked for again before the old one is gone.
		var again = server.Load<Note>("a.txt");
		Assert.NotEqual(a, again);
		app.Update();
		Assert.Null(TextOf(app, a));
		Assert.Equal("A", TextOf(app, again));
		Assert.Equal(1, NotesOf(app).Count);
		Assert.Equal(["a.txt", "a.txt"], _read);
	}

	[Fact]
	public void UnloadWhileItWaitsDropsIt()
	{
		Write("a.txt", "A");
		var app = NewApp();
		var server = ServerOf(app);
		var group = new AssetGroup();
		var a = server.Load<Note>("a.txt", group);
		Assert.Equal(1, group.Count);
		Assert.True(server.Unload(a));
		Assert.Equal(0, group.Count);
		// The place of the first one is taken, and it does not come into it.
		var added = NotesOf(app).Add(new() { Text = "own" });
		Assert.Equal(a.Index, added.Index);
		app.Update();
		Assert.Empty(_read);
		Assert.Null(TextOf(app, a));
		Assert.Equal("own", TextOf(app, added));
		Assert.Equal(1, NotesOf(app).Count);
	}

	[Fact]
	public void UnloadWhileItIsReadDropsIt()
	{
		using ManualResetEventSlim reading = new(), goOn = new();
		var app = NewApp(threads: true);
		app.RegisterAssetLoader(_ =>
		{
			reading.Set();
			goOn.Wait();
			return new Note { Text = "late" };
		}, "slow");
		var server = ServerOf(app);
		var slow = server.Load<Note>("a.slow");
		Assert.True(reading.Wait(TimeSpan.FromSeconds(20)));
		app.Update();
		Assert.Equal(LoadState.Loading, server.GetLoadState(slow));
		Assert.True(server.Unload(slow));
		goOn.Set();
		Write("b.txt", "B");
		var next = server.Load<Note>("b.txt");
		UpdateUntil(app, () => server.IsLoaded(next));
		for (var i = 0; i < 10; i++)
		{
			app.Update();
			Thread.Sleep(2);
		}
		Assert.Equal(1, NotesOf(app).Count);
		Assert.Null(TextOf(app, slow));
	}

	[Fact]
	public void WhatWasRemovedFromTheAssetsIsReadAgain()
	{
		Write("a.txt", "A");
		var app = NewApp();
		var server = ServerOf(app);
		var a = server.Load<Note>("a.txt");
		app.Update();
		Assert.True(NotesOf(app).Remove(a));
		Assert.Equal(LoadState.NotLoaded, server.GetLoadState(a));
		Assert.False(server.Unload(a));
		var again = server.Load<Note>("a.txt");
		app.Update();
		Assert.Equal("A", TextOf(app, again));
	}

	[Fact]
	public void ItIsChangedBeforeItIsThere()
	{
		Write("a.txt", "A");
		Write("b.txt", "B");
		var app = NewApp();
		var server = ServerOf(app);
		var a = server.Load<Note>("a.txt", note => note.Text += "!");
		var b = server.Load<Note>("b.txt", note => new Note { Text = note.Text + "?" });
		Assert.Equal(a, server.Load<Note>("a.txt", note => note.Text += " never"));
		app.Update();
		Assert.Equal(("A!", "B?"), (TextOf(app, a), TextOf(app, b)));
	}

	[Fact]
	public void OnlySoManyInAFrame()
	{
		for (var i = 0; i < 5; i++)
			Write($"{i}.txt", $"{i}");
		var app = NewApp(most: 2);
		var group = new AssetGroup();
		for (var i = 0; i < 5; i++)
			ServerOf(app).Load<Note>($"{i}.txt", group);
		List<int> loaded = [];
		for (var i = 0; i < 4; i++)
		{
			app.Update();
			loaded.Add(group.Loaded);
		}
		Assert.Equal([2, 4, 5, 5], loaded);
		Assert.Throws<ArgumentOutOfRangeException>(() => new App(ThreadingMode.Single).AddPlugin(new AssetPlugin { MaxPerFrame = 0 }));
	}

	[Fact]
	public void AGroupCountsAFileOnce()
	{
		Write("a.txt", "A");
		var app = NewApp();
		var group = new AssetGroup();
		Assert.True(group.IsDone);
		ServerOf(app).Load<Note>("a.txt", group);
		ServerOf(app).Load<Note>("a.txt", group);
		Assert.Equal((1, 0, false), (group.Count, group.Loaded, group.IsDone));
		app.Update();
		Assert.Equal((1, 1, true), (group.Count, group.Loaded, group.IsDone));
		var later = new AssetGroup();
		ServerOf(app).Load<Note>("a.txt", later);
		Assert.Equal((1, 1, true), (later.Count, later.Loaded, later.IsDone));
	}

	private App NewAppWithKits(bool finishFails = false, bool threads = false)
	{
		var app = NewApp(threads);
		app.AddResource(new Assets<Part>());
		var parts = app.GetResource<Assets<Part>>();
		return app.RegisterAssetLoader<Kit>(path =>
		{
			var count = int.Parse(File.ReadAllText(path));
			return () =>
			{
				if (finishFails)
					throw new InvalidOperationException("at last");
				return new Kit { Parts = [.. Enumerable.Range(0, count).Select(_ => parts.Add(new()))] };
			};
		}, kit => kit.Parts.ForEach(part => parts.Remove(part)), "kit");
	}

	[Fact]
	public void AnAssetBringsOthersAndTakesThemAway()
	{
		Write("a.kit", "3");
		Write("bad.kit", "three");
		var app = NewAppWithKits();
		var server = ServerOf(app);
		var parts = app.GetResource<Assets<Part>>();
		var kit = server.Load<Kit>("a.kit");
		var bad = server.Load<Kit>("bad.kit");
		app.Update();
		Assert.Equal(3, parts.Count);
		Assert.Equal(LoadState.Failed, server.GetLoadState(bad));
		server.Unload(kit);
		app.Update();
		Assert.Equal((0, 0), (parts.Count, app.GetResource<Assets<Kit>>().Count));

		// Changed by the caller, who fails: nothing is left over.
		var spoiled = server.Load<Kit>("a.kit", _ => throw new InvalidOperationException("then"));
		app.Update();
		Assert.Equal(LoadState.Failed, server.GetLoadState(spoiled));
		Assert.Equal(0, parts.Count);
	}

	// What makes the asset at last is code of the user: another thread may load meanwhile, and the file itself may be unloaded.
	[Fact]
	public void TheServerIsFreeWhileAnAssetIsMadeAtLast()
	{
		Write("a.kit", "3");
		Write("a.txt", "A");
		var app = NewAppWithKits();
		var server = ServerOf(app);
		var (parts, kits) = (app.GetResource<Assets<Part>>(), app.GetResource<Assets<Kit>>());
		var other = false;
		Handle<Kit> kit = default;
		var events = 0;
		app.AddSystem((EventReader<AssetLoadedEvent<Kit>> loaded, EventReader<AssetLoadFailedEvent<Kit>> failed) =>
		{
			foreach (var _ in loaded)
				events++;
			foreach (var _ in failed)
				events++;
		}).InStage(Stage.Update).Build();
		kit = server.Load<Kit>("a.kit", _ =>
		{
			var thread = new Thread(() => server.Load<Note>("a.txt"));
			thread.Start();
			other = thread.Join(TimeSpan.FromSeconds(20));
			server.Unload(kit);
		});
		app.Update();
		Assert.True(other);
		Assert.Equal((LoadState.NotLoaded, 0, 0, 0), (server.GetLoadState(kit), parts.Count, kits.Count, events));
		kits.Add(new());
		Assert.Equal(1, kits.Count);
		Assert.Empty(_errors);
	}

	[Fact]
	public void AnAssetIsRemovedThoughItsLoaderAndTheErrorHandlerThrow()
	{
		Write("a.kit", "3");
		var app = new App(ThreadingMode.Single).SetErrorHandler((_, error) => throw error);
		app.AddPlugin(new AssetPlugin { FilePath = _folder });
		app.RegisterAssetLoader<Kit>(_ => () => new Kit(), _ => throw new NotSupportedException(), "kit");
		var kit = ServerOf(app).Load<Kit>("a.kit");
		app.Update();
		Assert.Equal(1, app.GetResource<Assets<Kit>>().Count);
		ServerOf(app).Unload(kit);
		Assert.ThrowsAny<Exception>(app.Update);
		Assert.Equal(0, app.GetResource<Assets<Kit>>().Count);
	}

	// A group is kept as long as the game likes.
	[Fact]
	public void AGroupKeepsNothingOfWhatWasUnloaded()
	{
		Write("a.txt", "A");
		var app = NewApp(threads: true);
		var server = ServerOf(app);
		server.MaxPerFrame = 0;
		var group = new AssetGroup();
		var asset = LoadAndUnload(server, group);
		server.MaxPerFrame = int.MaxValue;
		app.Update();
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
		Assert.False(asset.IsAlive);
		Assert.Equal(0, group.Count);
		GC.KeepAlive(group);

		[MethodImpl(MethodImplOptions.NoInlining)]
		static WeakReference LoadAndUnload(AssetServer server, AssetGroup group)
		{
			WeakReference? made = null;
			var handle = server.Load<Note>("a.txt", note => { made = new(note); }, group);
			Assert.True(SpinWait.SpinUntil(() => server.Ready == 1, TimeSpan.FromSeconds(20)));
			server.Unload(handle);
			return made!;
		}
	}

	private static void Track<T>(App app, List<AssetEvent<T>> into) where T : notnull
		=> app.AddSystem((EventReader<AssetEvent<T>> events) => into.AddRange(events.AsSpan())).InStage(Stage.Update).Build();

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFileThatIsReadAgainTakesThePlaceOfTheOld(bool threads)
	{
		Write("a.txt", "A");
		var app = NewApp(threads);
		var server = ServerOf(app);
		List<AssetEvent<Note>> events = [];
		Track(app, events);
		var loadedEvents = 0;
		app.AddSystem((EventReader<AssetLoadedEvent<Note>> loaded) => loadedEvents += loaded.Count).InStage(Stage.Update).Build();
		var a = server.Load<Note>("a.txt", note => note.Text += "!");
		UpdateUntil(app, () => server.IsLoaded(a));
		Assert.Equal([new(AssetEventKind.Added, a), new(AssetEventKind.LoadedWithDependencies, a)], events);
		events.Clear();

		Write("a.txt", "B");
		Assert.True(server.Reload("./a.txt"));
		// The old one is there meanwhile.
		Assert.Equal((LoadState.Loaded, "A!"), (server.GetLoadState(a), TextOf(app, a)));
		UpdateUntil(app, () => TextOf(app, a) == "B!");
		Assert.Equal([new(AssetEventKind.Modified, a), new(AssetEventKind.LoadedWithDependencies, a)], events);
		Assert.Equal((LoadState.Loaded, 1, 1), (server.GetLoadState(a), NotesOf(app).Count, loadedEvents));
		Assert.Equal(a, server.Load<Note>("a.txt"));
		Assert.False(server.Reload("other.txt"));
		Assert.False(server.Reload("../a.txt"));
		Assert.False(server.Reload("a\0.txt"));
		Assert.Empty(_errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ADamagedFileLeavesTheOldOne(bool threads)
	{
		Write("a.kit", "3");
		var app = NewAppWithKits(threads: threads);
		var server = ServerOf(app);
		var failed = 0;
		app.AddSystem((EventReader<AssetLoadFailedEvent<Kit>> events) => failed += events.Count).InStage(Stage.Update).Build();
		var kit = server.Load<Kit>("a.kit");
		UpdateUntil(app, () => server.IsLoaded(kit));
		Write("a.kit", "three");
		server.Reload("a.kit");
		UpdateUntil(app, () => failed == 1);
		Assert.Contains("a.kit could not be loaded", Assert.Single(_errors).Message);
		Assert.Equal((LoadState.Loaded, 3), (server.GetLoadState(kit), app.GetResource<Assets<Part>>().Count));
		Assert.Null(server.GetLoadError(kit));

		// And it is right again under the same handle; what came with the old one is gone.
		Write("a.kit", "5");
		server.Reload("a.kit");
		UpdateUntil(app, () => app.GetResource<Assets<Kit>>().TryGet(kit, out var now) && now.Parts.Count == 5);
		Assert.Equal(5, app.GetResource<Assets<Part>>().Count);
		server.Unload(kit);
		app.Update();
		Assert.Equal((0, 0), (app.GetResource<Assets<Part>>().Count, app.GetResource<Assets<Kit>>().Count));
	}

	[Fact]
	public void AFileThatFailedComesUnderItsHandleWhenItIsReadAgain()
	{
		var app = NewApp();
		var server = ServerOf(app);
		var group = new AssetGroup();
		var a = server.Load<Note>("a.txt", group);
		var wrong = server.Load<Note>("a.xyz", group);
		app.Update();
		Assert.Equal((LoadState.Failed, 2), (server.GetLoadState(a), group.Failed));
		Write("a.txt", "A");
		Write("a.xyz", "A");
		Assert.True(server.Reload("a.txt"));
		Assert.False(server.Reload("a.xyz"));
		Assert.Equal((LoadState.Loading, false), (server.GetLoadState(a), group.IsDone));
		app.Update();
		Assert.Equal((LoadState.Loaded, "A", 1), (server.GetLoadState(a), TextOf(app, a), group.Loaded));
		Assert.Null(server.GetLoadError(a));
		Assert.Equal(LoadState.Failed, server.GetLoadState(wrong));
	}

	// What a thread has begun to read may be the old text: it is read once more, and not for each call.
	[Fact]
	public void AReloadWhileItIsReadCounts()
	{
		using SemaphoreSlim reading = new(0), goOn = new(0);
		var app = NewApp(threads: true);
		var text = "old";
		var reads = 0;
		app.RegisterAssetLoader(_ =>
		{
			var note = new Note { Text = Volatile.Read(ref text) };
			reads++;
			reading.Release();
			goOn.Wait();
			return note;
		}, "slow");
		var server = ServerOf(app);
		var slow = server.Load<Note>("a.slow");
		Assert.True(reading.Wait(TimeSpan.FromSeconds(20)));
		Volatile.Write(ref text, "new");
		for (var i = 0; i < 5; i++)
			Assert.True(server.Reload("a.slow"));
		goOn.Release(10);
		UpdateUntil(app, () => TextOf(app, slow) == "new");
		for (var i = 0; i < 5; i++)
			app.Update();
		Assert.Equal(2, reads);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void UnloadWhileItIsReadAgainFrees(bool threads)
	{
		Write("a.kit", "3");
		var app = NewAppWithKits(threads: threads);
		var server = ServerOf(app);
		var kit = server.Load<Kit>("a.kit");
		UpdateUntil(app, () => server.IsLoaded(kit));
		server.Reload("a.kit");
		Assert.True(server.Unload(kit));
		var again = server.Load<Kit>("a.kit");
		UpdateUntil(app, () => server.IsLoaded(again));
		for (var i = 0; i < 5; i++)
			app.Update();
		Assert.Equal((3, 1), (app.GetResource<Assets<Part>>().Count, app.GetResource<Assets<Kit>>().Count));
	}

	/// <summary>As if this had changed on the disk, and then nothing for a while.</summary>
	private void HasChanged(App app, string name, int later = AssetServer.Quiet)
	{
		var now = Environment.TickCount64;
		ServerOf(app).Touch(Path.Combine(_folder, name));
		ServerOf(app).ReloadTouched(now + later + 50);
	}

	[Fact]
	public void AFileIsReadAgainOnceItIsQuiet()
	{
		Write("a.txt", "A");
		var app = NewApp();
		var server = ServerOf(app);
		var a = server.Load<Note>("a.txt");
		app.Update();
		Write("a.txt", "B");
		HasChanged(app, "other.txt");
		app.Update();
		Assert.Equal("A", TextOf(app, a));
		HasChanged(app, "a.txt", later: -100);
		app.Update();
		Assert.Equal("A", TextOf(app, a));
		HasChanged(app, "a.txt");
		app.Update();
		Assert.Equal("B", TextOf(app, a));
		app.Update();
		Assert.Equal(2, _read.Count);
		Assert.Empty(_errors);
	}

	[Fact]
	public void AFileThatIsLockedIsTriedAgainAndGivenUpAtLast()
	{
		Write("a.txt", "A");
		var app = NewApp();
		var server = ServerOf(app);
		var a = server.Load<Note>("a.txt");
		app.Update();
		Write("a.txt", "B");
		var tries = 0;
		app.RegisterAssetLoader(path =>
		{
			tries++;
			return ReadNote(path);
		}, "log");
		Write("a.log", "A");
		var log = server.Load<Note>("a.log");
		app.Update();
		tries = 0;
		using (new FileStream(Path.Combine(_folder, "a.log"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			HasChanged(app, "a.log");
			for (var i = 0; i < 20; i++)
			{
				app.Update();
				server.ReloadTouched(Environment.TickCount64 + AssetServer.Quiet);
				if (i == 5)
					Assert.Empty(_errors);
			}
		}
		Assert.Equal(11, tries);
		Assert.Contains("a.log could not be loaded", Assert.Single(_errors).Message);
		Assert.Equal("A", TextOf(app, log));

		// By hand it is not tried again: the caller sees what is wrong.
		using (new FileStream(Path.Combine(_folder, "a.log"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			server.Reload("a.log");
			app.Update();
		}
		Assert.Equal((12, 2), (tries, _errors.Count));
		HasChanged(app, "a.log");
		app.Update();
		Assert.Equal((13, 2), (tries, _errors.Count));
	}

	private App NewWatchingApp(bool threads = true)
	{
		var app = new App(new World(), threads ? new ThreadedSystemExecutor(2) : new SequentialSystemExecutor());
		app.SetErrorHandler((_, error) => _errors.Add(error));
		app.AddPlugin(new AssetPlugin { FilePath = _folder, WatchForChanges = true });
		return app.RegisterAssetLoader(ReadNote, "txt", "md");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AChangeOnTheDiskIsSeen(bool threads)
	{
		Write("sub/a.txt", "A");
		var app = NewWatchingApp(threads);
		var server = ServerOf(app);
		Assert.True(server.WatchingForChanges);
		Assert.False(ServerOf(NewApp()).WatchingForChanges);
		var a = server.Load<Note>("sub/a.txt");
		var missing = server.Load<Note>("sub/late.txt");
		UpdateUntil(app, () => server.IsLoaded(a) && server.GetLoadState(missing) == LoadState.Failed);
		_errors.Clear();
		Write("sub/a.txt", "B");
		UpdateUntil(app, () => TextOf(app, a) == "B");
		// As editors do: another file that gets its name.
		Write("sub/a.txt~", "C");
		File.Move(Path.Combine(_folder, "sub", "a.txt~"), Path.Combine(_folder, "sub", "a.txt"), overwrite: true);
		UpdateUntil(app, () => TextOf(app, a) == "C");
		Write("sub/late.txt", "late");
		UpdateUntil(app, () => TextOf(app, missing) == "late");
		// A folder that comes with all that is in it.
		File.Delete(Path.Combine(_folder, "sub", "a.txt"));
		Write("other/a.txt", "D");
		Directory.Delete(Path.Combine(_folder, "sub"), recursive: true);
		Directory.Move(Path.Combine(_folder, "other"), Path.Combine(_folder, "sub"));
		UpdateUntil(app, () => TextOf(app, a) == "D");
		Assert.Empty(_errors);
	}

	// As one that a program is just writing into the folder.
	[Fact]
	public void ANewFileThatIsLockedIsTriedAgainWhileTheServerWatches()
	{
		Write("a.txt", "A");
		var app = NewWatchingApp(threads: false);
		var server = ServerOf(app);
		Handle<Note> a, missing;
		using (new FileStream(Path.Combine(_folder, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			a = server.Load<Note>("a.txt");
			missing = server.Load<Note>("missing.txt");
			app.Update();
			Assert.Equal((LoadState.Loading, LoadState.Failed), (server.GetLoadState(a), server.GetLoadState(missing)));
			Assert.Contains("missing.txt", Assert.Single(_errors).Message);
		}
		server.ReloadTouched(Environment.TickCount64 + AssetServer.Quiet);
		app.Update();
		Assert.Equal("A", TextOf(app, a));
		Assert.Single(_errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void APartThatIsAskedForWhileItsFileIsLockedWaitsToo(bool isThere)
	{
		Write("a.book", "one=red");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		List<string> failed = [];
		app.AddSystem((EventReader<AssetLoadFailedEvent<Word>> events) =>
		{
			foreach (var e in events)
				failed.Add(e.Path);
		}).InStage(Stage.Update).Build();
		if (isThere)
		{
			server.Load<Note>("a.book");
			app.Update();
			Write("a.book", "one=red\ntwo=blue");
		}
		else
			Write("a.book", "two=blue");
		Handle<Word> two;
		using (new FileStream(Path.Combine(_folder, "a.book"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			if (!isThere)
				server.Load<Note>("a.book");
			HasChanged(app, "a.book");
			app.Update();
			two = server.Load<Word>("a.book#two");
			app.Update();
			app.Update();
			Assert.Equal(LoadState.Loading, server.GetLoadState(two));
		}
		server.ReloadTouched(Environment.TickCount64 + AssetServer.Quiet);
		app.Update();
		app.Update();
		Assert.Equal("blue", WordOf(app, two));
		Assert.Empty(failed);
		Assert.Empty(_errors);
	}

	// As a model says it of the .bin that it names.
	[Fact]
	public void ANewFileWhoseSecondFileIsMissingFailsAtOnceWhileTheServerWatches()
	{
		var app = NewWatchingApp(threads: false);
		app.RegisterAssetLoader<Part>(_ => throw new IOException("buffer 0: it is missing", new FileNotFoundException()), "part");
		var part = ServerOf(app).Load<Part>("a.part");
		app.Update();
		Assert.Equal(LoadState.Failed, ServerOf(app).GetLoadState(part));
		Assert.Single(_errors);
	}

	[Fact]
	public void AFileIsFollowedWhenOnlyTheCaseOfItsNameChanges()
	{
		if (OperatingSystem.IsLinux())
			return;
		Write("a.txt", "A");
		var app = NewApp();
		var a = ServerOf(app).Load<Note>("a.txt");
		app.Update();
		Write("a.txt", "B");
		HasChanged(app, "A.txt");
		app.Update();
		Assert.Equal("B", TextOf(app, a));
	}

	[Fact]
	public void AFolderThatIsNotThereCannotBeWatched()
		=> Assert.Throws<ArgumentException>(() => new App(ThreadingMode.Single).AddPlugin(new AssetPlugin { FilePath = Path.Combine(_folder, "none"), WatchForChanges = true }));

	// Then the system tells of nothing any more. Elsewhere than on Windows it does not say so.
	[Fact]
	public void AFolderThatIsGoneIsReported()
	{
		if (!OperatingSystem.IsWindows())
			return;
		var app = NewWatchingApp();
		Directory.Delete(_folder, recursive: true);
		UpdateUntil(app, () => _errors.Count > 0);
		Assert.Contains(_folder, _errors[0].Message);
		Directory.CreateDirectory(_folder);
	}

	[Fact]
	public void AFrameThatWatchesAllocatesNothing()
	{
		Write("a.txt", "A");
		var app = NewWatchingApp(threads: false);
		var a = ServerOf(app).Load<Note>("a.txt");
		UpdateUntil(app, () => ServerOf(app).IsLoaded(a));
		for (var i = 0; i < 50; i++)
			app.Update();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[Fact]
	public void AnAppThatWatchesIsFreedWhenItIsDropped()
	{
		Write("a.txt", "A");
		var app = WatchAndDrop();
		for (var i = 0; i < 100 && app.IsAlive; i++)
		{
			Thread.Sleep(10);
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
		Assert.False(app.IsAlive);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private WeakReference WatchAndDrop()
	{
		var app = NewWatchingApp();
		ServerOf(app).Load<Note>("a.txt");
		app.Update();
		return new(app);
	}

	private sealed record Word(string Text);
	private readonly record struct Count(int Value);

	private readonly List<(string Text, bool IsReplaced)> _bookUnloads = [];

	/// <summary>A book has a word in each line, "label=text", and may name a file that it is made of: "+file".</summary>
	private App NewAppWithBooks(bool threads = false)
	{
		var app = NewApp(threads);
		app.AddResource(new Assets<Word>()).AddResource(new Assets<Count>());
		return app.RegisterLabeledAssetLoader<Note>(context =>
		{
			var name = Path.GetFileName(context.Path);
			lock (_read)
				_read.Add(name);
			var text = File.ReadAllText(context.Path);
			var words = new Dictionary<string, Word>();
			List<(string Label, Word Word)> lines = [];
			foreach (var line in text.Split('\n'))
			{
				if (line.StartsWith('+'))
				{
					var other = Path.Combine(Path.GetDirectoryName(context.Path)!, line[1..]);
					context.AddLoaderDependency(other);
					lines.Add(("more", new(File.ReadAllText(other))));
				}
				else if (line.Split('=') is [var label, var word])
				{
					// The same word is the same object, as the meshes of a model are.
					if (!words.TryGetValue(word, out var made))
						words.Add(word, made = new(word));
					lines.Add((label, made));
				}
			}
			return () =>
			{
				foreach (var (label, word) in lines)
					context.AddLabeledAsset(label, word);
				context.AddLabeledAsset("count", new Count(lines.Count));
				if (text.Contains("bad"))
					throw new InvalidDataException("bad");
				return new Note { Text = text };
			};
		}, (note, isReplaced) => _bookUnloads.Add((note.Text, isReplaced)), "book");
	}

	private static string? WordOf(App app, Handle<Word> handle) => app.GetResource<Assets<Word>>().TryGet(handle, out var word) ? word.Text : null;

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PartsOfAFileComeWithItAndItIsReadOnce(bool threads)
	{
		Write("a.book", "one=red\ntwo=blue");
		var app = NewAppWithBooks(threads);
		var server = ServerOf(app);
		var group = new AssetGroup();
		List<string> events = [];
		app.AddSystem((EventReader<AssetLoadedEvent<Word>> loaded, EventReader<AssetEvent<Word>> changes) =>
		{
			foreach (var e in loaded)
				events.Add(e.Path);
			foreach (var e in changes)
				events.Add($"{e.Kind} {server.GetPath(e.Handle)}");
		}).InStage(Stage.Update).Build();
		var one = server.Load<Word>("a.book#one", group);
		var count = server.Load<Count>("./a.book#count", group);
		Assert.Equal((LoadState.Loading, 2), (server.GetLoadState(one), group.Count));
		Assert.Equal(one, server.Load<Word>("a.book#one"));
		Assert.Equal(one, server.Load<Word>(Path.Combine(_folder, "a.book") + "#one"));
		UpdateUntil(app, () => group.IsDone);
		Assert.Equal(2, group.Loaded);
		Assert.Equal("red", WordOf(app, one));
		Assert.True(app.GetResource<Assets<Count>>().TryGet(count, out var two) && two.Value == 2);
		Assert.True(server.IsLoadedWithDependencies(one));
		Assert.Equal(["a.book#one", "Added a.book#one", "Added a.book#two", "LoadedWithDependencies a.book#one", "LoadedWithDependencies a.book#two"], events);

		// One that nobody had asked for, and the file itself.
		var blue = server.Load<Word>("a.book#two");
		Assert.Equal((LoadState.Loaded, "blue"), (server.GetLoadState(blue), WordOf(app, blue)));
		Assert.Equal("a.book#two", server.GetPath(blue));
		Assert.True(server.IsLoaded(server.Load<Note>("a.book")));
		app.Update();
		Assert.Equal(["a.book"], _read);
		Assert.Empty(_errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void APartKeepsItsHandleWhenTheFileIsReadAgain(bool threads)
	{
		Write("a.book", "one=red\ntwo=blue");
		var app = NewAppWithBooks(threads);
		var server = ServerOf(app);
		var one = server.Load<Word>("a.book#one");
		var three = server.Load<Word>("a.book#three");
		UpdateUntil(app, () => server.IsLoaded(one));
		Assert.Equal(LoadState.Failed, server.GetLoadState(three));
		Assert.Equal("a.book#three could not be loaded: The file has no Word with this label. It has: one, two.", Assert.Single(_errors).Message);
		_errors.Clear();
		var two = server.Load<Word>("a.book#two");

		Write("a.book", "one=green\nthree=black");
		Assert.True(server.Reload("a.book#one"));
		UpdateUntil(app, () => WordOf(app, one) == "green");
		// What is not in it any more stays: something may still show it.
		Assert.Equal(("blue", "black"), (WordOf(app, two), WordOf(app, three)));
		Assert.Equal(LoadState.Loaded, server.GetLoadState(three));
		Assert.Equal([("one=red\ntwo=blue", true)], _bookUnloads);
		Assert.Empty(_errors);

		Assert.True(server.Unload(server.Load<Note>("a.book")));
		app.Update();
		Assert.Equal((0, 0, 0), (app.GetResource<Assets<Word>>().Count, app.GetResource<Assets<Count>>().Count, NotesOf(app).Count));
		Assert.Equal((LoadState.NotLoaded, LoadState.NotLoaded), (server.GetLoadState(one), server.GetLoadState(three)));
		Assert.Equal(("one=green\nthree=black", false), _bookUnloads[1]);
	}

	[Fact]
	public void TheSamePartUnderTwoLabelsIsOneAsset()
	{
		Write("a.book", "one=red\ntwo=red\nthree=red");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var words = app.GetResource<Assets<Word>>();
		var three = server.Load<Word>("a.book#three");
		app.Update();
		Assert.Equal(2, words.Count);
		var one = server.Load<Word>("a.book#one");
		Assert.Equal(one, server.Load<Word>("a.book#two"));
		// It had its handle before anybody knew.
		Assert.NotEqual(one, three);
		Assert.Equal("red", WordOf(app, three));

		server.Reload("a.book");
		app.Update();
		Assert.Equal((2, one, one), (words.Count, server.Load<Word>("a.book#one"), server.Load<Word>("a.book#two")));

		Write("a.book", "one=red\ntwo=blue\nthree=red");
		server.Reload("a.book");
		app.Update();
		var two = server.Load<Word>("a.book#two");
		Assert.Equal(("red", "blue", "red"), (WordOf(app, one), WordOf(app, two), WordOf(app, three)));
		server.Unload(server.Load<Note>("a.book"));
		app.Update();
		Assert.Equal(0, words.Count);
		Assert.Empty(_errors);
	}

	// As two textures of a model that show the same picture, when its materials name them the other way round.
	[Fact]
	public void LabelsOfOnePartMayComeInAnotherOrder()
	{
		Write("a.book", "one=red\ntwo=red");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var one = server.Load<Word>("a.book#one");
		app.Update();
		foreach (var text in new[] { "two=green\none=green", "one=blue\ntwo=blue", "two=black\none=white", "one=red\ntwo=red", "two=pink\none=pink" })
		{
			Write("a.book", text);
			server.Reload("a.book");
			app.Update();
			Assert.Empty(_errors);
			foreach (var line in text.Split('\n'))
				Assert.Equal(line[4..], WordOf(app, server.Load<Word>($"a.book#{line[..3]}")));
		}
		server.Unload(server.Load<Note>("a.book"));
		app.Update();
		Assert.Equal((LoadState.NotLoaded, 0), (server.GetLoadState(one), app.GetResource<Assets<Word>>().Count));
	}

	[Theory]
	[InlineData("one=green\ntwo=blue\nx=bad")]
	[InlineData("two=green\none=blue\nx=bad")]
	[InlineData("three=green\ntwo=green\none=blue\nfour=blue\nx=bad")]
	public void LabelsOfOnePartStayWhenTheLastStepFails(string bad)
	{
		Write("a.book", "one=red\ntwo=red\nthree=pink");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		server.Load<Note>("a.book");
		app.Update();
		var words = app.GetResource<Assets<Word>>();
		var before = new[] { "one", "./a.book#two", "two", "three" }.Select(name => server.Load<Word>(name.Contains('#') ? name : $"a.book#{name}")).ToArray();
		Assert.Equal(before[0], before[2]);
		for (var i = 0; i < 2; i++)
		{
			Write("a.book", bad);
			server.Reload("a.book");
			app.Update();
			_errors.Clear();
			Assert.Equal(before, new[] { "a.book#one", "./a.book#two", "a.book#two", "a.book#three" }.Select(path => server.Load<Word>(path)));
			Assert.Equal(("red", "pink", 2), (WordOf(app, before[0]), WordOf(app, before[3]), words.Count));
			Assert.Equal("a.book#one", server.GetPath(before[0]));
		}
		// A label that only the bad file had.
		var four = server.Load<Word>("a.book#four");
		app.Update();
		Assert.Equal(LoadState.Failed, server.GetLoadState(four));
		_errors.Clear();

		Write("a.book", "one=green\ntwo=blue");
		server.Reload("a.book");
		app.Update();
		Assert.Equal(("green", "blue"), (WordOf(app, server.Load<Word>("a.book#one")), WordOf(app, server.Load<Word>("a.book#two"))));
		server.Unload(server.Load<Note>("a.book"));
		app.Update();
		Assert.Equal(0, words.Count);
		Assert.Equal(20, Enumerable.Range(0, 20).Select(_ => words.Add(new("x"))).ToHashSet().Count);
		Assert.Empty(_errors);
	}

	[Fact]
	public void APathThatIsFirstAskedForInALastStepThatFailsIsForgottenWithItsFile()
	{
		Write("a.book", "one=red\ntwo=red");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var isBad = false;
		var book = server.Load<Note>("a.book", _ =>
		{
			if (!isBad)
				return;
			server.Load<Word>("./a.book#one");
			throw new InvalidDataException("bad");
		});
		app.Update();
		isBad = true;
		Write("a.book", "one=green\ntwo=blue");
		server.Reload("a.book");
		app.Update();
		Assert.Single(_errors);
		Assert.Equal(server.Load<Word>("a.book#one"), server.Load<Word>("./a.book#one"));
		server.Unload(book);
		app.Update();
		Assert.Equal(LoadState.Loading, server.GetLoadState(server.Load<Word>("./a.book#one")));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFileThatIsMendedWhileItFailsAtLastIsLoaded(bool isThere)
	{
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		List<string> failed = [];
		app.AddSystem((EventReader<AssetLoadFailedEvent<Note>> books, EventReader<AssetLoadFailedEvent<Word>> words) =>
		{
			foreach (var e in books)
				failed.Add(e.Path);
			foreach (var e in words)
				failed.Add(e.Path);
		}).InStage(Stage.Update).Build();
		Write("a.book", "one=red");
		var mends = !isThere;
		var book = server.Load<Note>("a.book", _ =>
		{
			if (!mends)
				return;
			mends = false;
			Write("a.book", "one=blue");
			server.Reload("a.book");
			throw new InvalidDataException("at last");
		});
		var one = server.Load<Word>("a.book#one");
		if (isThere)
		{
			app.Update();
			Assert.Equal("red", WordOf(app, one));
			mends = true;
			server.Reload("a.book");
		}
		app.Update();
		Assert.Equal((isThere ? LoadState.Loaded : LoadState.Loading, isThere ? "red" : null), (server.GetLoadState(one), WordOf(app, one)));
		app.Update();
		app.Update();
		Assert.Equal((LoadState.Loaded, LoadState.Loaded, "blue"), (server.GetLoadState(book), server.GetLoadState(one), WordOf(app, one)));
		Assert.Empty(failed);
		Assert.Empty(_errors);
	}

	// As a model whose last step reads the animations of another file.
	[Fact]
	public void AFileThatIsLockedAtTheLastStepIsTriedAgain()
	{
		Write("a.book", "one=red");
		Write("more.bin", "1");
		var more = Path.Combine(_folder, "more.bin");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var book = server.Load<Note>("a.book", note => { note.Text = File.ReadAllText(more); });
		var one = server.Load<Word>("a.book#one");
		app.Update();
		Write("more.bin", "2");
		Write("a.book", "one=blue");
		using (new FileStream(more, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			HasChanged(app, "a.book");
			app.Update();
			Assert.Equal(("1", "red"), (TextOf(app, book), WordOf(app, one)));
		}
		server.ReloadTouched(Environment.TickCount64 + AssetServer.Quiet);
		app.Update();
		Assert.Equal(("2", "blue"), (TextOf(app, book), WordOf(app, one)));
		Assert.Empty(_errors);
	}

	[Fact]
	public void FilesThatAreSavedTogetherAreReadOnce()
	{
		Write("a.book", "one=red\n+more.bin");
		Write("more.bin", "1");
		var app = NewAppWithBooks();
		var one = ServerOf(app).Load<Word>("a.book#one");
		app.Update();
		ServerOf(app).Touch(Path.Combine(_folder, "more.bin"));
		HasChanged(app, "a.book");
		app.Update();
		app.Update();
		Assert.Equal(["a.book", "a.book"], _read);
		Assert.True(ServerOf(app).IsLoaded(one));
	}

	[Fact]
	public void WhatWaitsForAnotherFileTellsOnceThatAllIsThere()
	{
		var app = NewApp();
		app.RegisterAssetLoader(_ =>
		{
			ServerOf(app).Load<Note>("b.txt");
			return new Kit();
		}, "kit");
		List<AssetEvent<Kit>> events = [];
		Track(app, events);
		var kit = ServerOf(app).Load<Kit>("a.kit");
		for (var i = 0; i < 4; i++)
		{
			app.Update();
			ServerOf(app).Reload("a.kit");
		}
		app.Update();
		Assert.DoesNotContain(events, e => e.Kind == AssetEventKind.LoadedWithDependencies);
		Write("b.txt", "B");
		ServerOf(app).Reload("b.txt");
		app.Update();
		app.Update();
		Assert.Single(events, e => e.Kind == AssetEventKind.LoadedWithDependencies);
	}

	[Fact]
	public void AFileThatIsRemovedFromTheAssetsTakesItsParts()
	{
		Write("a.book", "one=red\ntwo=blue");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var one = server.Load<Word>("a.book#one");
		app.Update();
		Assert.True(NotesOf(app).Remove(server.Load<Note>("a.book")));
		app.Update();
		Assert.Equal((LoadState.NotLoaded, 0, 0), (server.GetLoadState(one), app.GetResource<Assets<Word>>().Count, app.GetResource<Assets<Count>>().Count));
		one = server.Load<Word>("a.book#one");
		app.Update();
		Assert.Equal(("red", 2, 1), (WordOf(app, one), app.GetResource<Assets<Word>>().Count, NotesOf(app).Count));
		Assert.Empty(_errors);
	}

	[Fact]
	public void AFileThatFailsFailsItsParts()
	{
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		List<string> failed = [];
		app.AddSystem((EventReader<AssetLoadFailedEvent<Word>> events) =>
		{
			foreach (var e in events)
				failed.Add($"{e.Path}: {e.Error.GetType().Name}");
		}).InStage(Stage.Update).Build();
		var one = server.Load<Word>("a.book#one");
		app.Update();
		Assert.Equal(LoadState.Failed, server.GetLoadState(one));
		// Once, for the file.
		Assert.Single(_errors);
		// Asked for when that is known.
		var two = server.Load<Word>("a.book#two");
		Assert.Equal(LoadState.Loading, server.GetLoadState(two));
		app.Update();
		Assert.IsType<FileNotFoundException>(server.GetLoadError(two));
		Assert.Single(_errors);
		Assert.Equal(["a.book#one: FileNotFoundException", "a.book#two: FileNotFoundException"], failed);

		// At its last step, after the parts were added.
		Write("a.book", "one=red\nx=bad");
		server.Reload("a.book");
		app.Update();
		Assert.Equal((LoadState.Failed, 0, 0), (server.GetLoadState(one), app.GetResource<Assets<Word>>().Count, app.GetResource<Assets<Count>>().Count));
		Write("a.book", "one=red\ntwo=blue");
		server.Reload("a.book");
		app.Update();
		Assert.Equal(("red", "blue"), (WordOf(app, one), WordOf(app, two)));
		// And then the old ones come back.
		Write("a.book", "one=green\nx=bad\ny=new");
		server.Reload("a.book");
		app.Update();
		Assert.Equal(("red", "blue", 2), (WordOf(app, one), WordOf(app, two), app.GetResource<Assets<Word>>().Count));
		Assert.Equal(3, _errors.Count);
	}

	[Fact]
	public void PartsThatWereRemovedAreReadAgain()
	{
		Write("a.book", "one=red\ntwo=blue");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var words = app.GetResource<Assets<Word>>();
		var one = server.Load<Word>("a.book#one");
		var two = server.Load<Word>("a.book#two");
		app.Update();
		Assert.True(server.Unload(one));
		Assert.True(words.Remove(two));
		app.Update();
		Assert.Equal((0, LoadState.NotLoaded), (words.Count, server.GetLoadState(two)));
		var again = server.Load<Word>("a.book#one");
		app.Update();
		Assert.Equal(("red", 2, 2), (WordOf(app, again), _read.Count, words.Count));

		// While it is loading.
		server.Unload(server.Load<Note>("a.book"));
		app.Update();
		one = server.Load<Word>("a.book#one");
		two = server.Load<Word>("a.book#two");
		Assert.True(server.Unload(one));
		app.Update();
		Assert.Equal((LoadState.NotLoaded, LoadState.Loaded, 2), (server.GetLoadState(one), server.GetLoadState(two), words.Count));
		server.Unload(server.Load<Note>("a.book"));
		app.Update();
		one = server.Load<Word>("a.book#one");
		server.Unload(server.Load<Note>("a.book"));
		app.Update();
		Assert.Equal((LoadState.NotLoaded, 0), (server.GetLoadState(one), words.Count));
		// No handle is given out twice.
		var handles = Enumerable.Range(0, 20).Select(_ => words.Add(new("x"))).ToHashSet();
		Assert.Equal((20, 20), (handles.Count, words.Count));
	}

	[Fact]
	public void UnloadAtTheLastStepFreesTheParts()
	{
		Write("a.book", "one=red\ntwo=blue");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var words = app.GetResource<Assets<Word>>();
		Handle<Note> book = default;
		var one = server.Load<Word>("a.book#one");
		book = server.Load<Note>("a.book");
		server.Unload(book);
		book = server.Load<Note>("a.book", _ => { server.Unload(book); });
		one = server.Load<Word>("a.book#one");
		app.Update();
		Assert.Equal((LoadState.NotLoaded, LoadState.NotLoaded, 0, 0), (server.GetLoadState(book), server.GetLoadState(one), words.Count, NotesOf(app).Count));
		Assert.Equal(20, Enumerable.Range(0, 20).Select(_ => words.Add(new("x"))).ToHashSet().Count);
		Assert.Empty(_errors);
	}

	// Files of today may have it in their names.
	[Fact]
	public void ANameWithTheSignOfALabelIsAFile()
	{
		Write("a#1.txt", "A");
		Write("b#/a.book", "one=red");
		Write("c.book", "x.txt=red");
		Write("c.book#x.txt", "C");
		var app = NewAppWithBooks();
		var server = ServerOf(app);
		var a = server.Load<Note>("a#1.txt");
		var b = server.Load<Note>("b#/a.book");
		var one = server.Load<Word>("b#/a.book#one");
		app.Update();
		Assert.Equal(("A", "one=red", "red"), (TextOf(app, a), TextOf(app, b), WordOf(app, one)));
		Assert.Equal("a#1.txt", server.GetPath(a));
		var c = server.Load<Note>("c.book#x.txt");
		app.Update();
		Assert.Equal("C", TextOf(app, c));
		Assert.True(server.Reload("a#1.txt"));

		var no = server.Load<Note>("a.txt#one");
		var outside = server.Load<Word>("../a.book#one");
		app.Update();
		Assert.IsType<NotSupportedException>(server.GetLoadError(no));
		Assert.IsType<UnauthorizedAccessException>(server.GetLoadError(outside));
		Assert.Throws<InvalidOperationException>(() => server.Load<Part>("a.book#one"));
		Assert.Contains("no loader for Word", Assert.Throws<InvalidOperationException>(() => server.Load<Word>("a.txt#one")).Message);
		Assert.Throws<ArgumentException>(() => server.Load<Note>("a.book#x", _ => { }));
	}

	[Fact]
	public void PartsAreAddedAtTheLastStepWithALabelEach()
	{
		foreach (var name in new[] { "early", "twice", "empty", "sign" })
			Write($"{name}.book", name);
		var app = NewAppWithBooks();
		app.RegisterLabeledAssetLoader<Note>(context =>
		{
			var name = Path.GetFileNameWithoutExtension(context.Path);
			if (name == "early")
				context.AddLabeledAsset("a", new Word(""));
			return () =>
			{
				context.AddLabeledAsset(name switch { "empty" => "", "sign" => "a#b", _ => "a" }, new Word("1"));
				context.AddLabeledAsset("a", new Word("2"));
				return new();
			};
		}, null, "book");
		foreach (var name in new[] { "early", "twice", "empty", "sign" })
		{
			var book = ServerOf(app).Load<Note>($"{name}.book");
			app.Update();
			Assert.True(ServerOf(app).GetLoadError(book) is InvalidOperationException or ArgumentException);
		}
		Assert.Equal(0, app.GetResource<Assets<Word>>().Count);
	}

	[Fact]
	public void AFileFollowsTheOthersThatItIsMadeOf()
	{
		Write("a.book", "one=red\n+more.bin");
		var app = NewAppWithBooks();
		var more = ServerOf(app).Load<Word>("a.book#more");
		app.Update();
		Assert.Equal(LoadState.Failed, ServerOf(app).GetLoadState(more));
		Write("more.bin", "1");
		HasChanged(app, "more.bin");
		app.Update();
		Assert.Equal("1", WordOf(app, more));
		Write("more.bin", "2");
		HasChanged(app, "more.bin");
		app.Update();
		Assert.Equal("2", WordOf(app, more));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFolderIsLoadedWithAllThatIsInIt(bool threads)
	{
		Write("level/b.txt", "B");
		Write("level/a.txt", "A");
		Write("level/deep/c.book", "one=red");
		Write("level/none.xyz", "?");
		Write("other.txt", "O");
		Directory.CreateDirectory(Path.Combine(_folder, "empty"));
		var app = NewAppWithBooks(threads);
		var server = ServerOf(app);
		List<AssetEvent<LoadedFolder>> events = [];
		Track(app, events);
		var group = new AssetGroup();
		var folder = server.LoadFolder("level", group);
		Assert.Equal(folder, server.LoadFolder("level/", group));
		Assert.Equal("level", server.GetPath(folder));
		var empty = server.LoadFolder("empty");
		Assert.Equal((1, false), (group.Count, server.IsLoadedWithDependencies(folder)));
		UpdateUntil(app, () => server.IsLoadedWithDependencies(folder) && server.IsLoadedWithDependencies(empty));
		Assert.Equal((4, 4, true), (group.Count, group.Loaded, group.IsDone));
		Assert.True(app.GetResource<Assets<LoadedFolder>>().TryGet(folder, out var files));
		Assert.Equal(["A", "B", "one=red"], files.Handles.Select(file => file.TryTyped<Note>(out var note) ? TextOf(app, note) : null));
		Assert.False(files.Handles[0].TryTyped<Word>(out _));
		Assert.Single(events, new AssetEvent<LoadedFolder>(AssetEventKind.LoadedWithDependencies, folder));

		// Files come and go.
		Write("level/deep/d.txt", "D");
		Write("level/deep/e.txt", "E");
		File.Delete(Path.Combine(_folder, "level", "b.txt"));
		Assert.True(server.Reload("level"));
		UpdateUntil(app, () => app.GetResource<Assets<LoadedFolder>>().TryGet(folder, out files) && files.Handles.Count == 4 && server.IsLoadedWithDependencies(folder));
		Assert.Equal(["A", "one=red", "D", "E"], files.Handles.Select(file => file.TryTyped<Note>(out var note) ? TextOf(app, note) : null));
		Assert.Equal(6, group.Count);
		Assert.Empty(_errors);
	}

	[Fact]
	public void AFolderThatIsNotThereFailsAndTheWholeOneIsAllowed()
	{
		Write("a.txt", "A");
		Write("sub/b.bad", "B");
		var app = NewApp();
		app.RegisterAssetLoader<Part>(new Func<string, Part>(_ => throw new InvalidDataException("bad")), "bad");
		var server = ServerOf(app);
		var none = server.LoadFolder("none");
		var outside = server.LoadFolder("..");
		var group = new AssetGroup();
		var all = server.LoadFolder("", group);
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.IsType<DirectoryNotFoundException>(server.GetLoadError(none));
		Assert.IsType<UnauthorizedAccessException>(server.GetLoadError(outside));
		Assert.Equal((LoadState.Loaded, false), (server.GetLoadState(all), server.IsLoadedWithDependencies(all)));
		Assert.Equal((3, 1, true), (group.Count, group.Failed, group.IsDone));
		// It is mended.
		app.RegisterAssetLoader(_ => new Part(), "bad");
		Assert.Equal(all, server.LoadFolder("."));
	}

	[Fact]
	public void AWatchedFolderFollowsItsFiles()
	{
		Write("level/deep/a.txt", "A");
		var app = NewWatchingApp();
		var server = ServerOf(app);
		var folder = server.LoadFolder("level");
		int Count() => app.GetResource<Assets<LoadedFolder>>().TryGet(folder, out var files) ? files.Handles.Count : 0;
		UpdateUntil(app, () => Count() == 1 && server.IsLoadedWithDependencies(folder));
		Write("level/deep/b.txt", "B");
		UpdateUntil(app, () => Count() == 2 && server.IsLoadedWithDependencies(folder));
		File.Delete(Path.Combine(_folder, "level", "deep", "a.txt"));
		UpdateUntil(app, () => Count() == 1);
		Assert.Empty(_errors);
	}

	// Of files that name each other in a circle too.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFileIsThereWithAllThatItsLoaderAskedFor(bool threads)
	{
		Write("a.list", "b.list,c.txt");
		Write("b.list", "a.list,d.txt");
		Write("c.txt", "C");
		var app = NewApp(threads);
		var server = ServerOf(app);
		app.RegisterAssetLoader(path =>
		{
			List<object> named = [];
			foreach (var name in File.ReadAllText(path).Split(','))
				named.Add(name.EndsWith("txt") ? server.Load<Note>(name) : server.Load<List<object>>(name));
			return named;
		}, "list");
		List<AssetEvent<List<object>>> events = [];
		Track(app, events);
		var (a, b) = (server.Load<List<object>>("a.list"), server.Load<List<object>>("b.list"));
		var d = server.Load<Note>("d.txt");
		UpdateUntil(app, () => server.IsLoaded(a) && server.IsLoaded(b) && server.GetLoadState(d) == LoadState.Failed);
		app.Update();
		Assert.False(server.IsLoadedWithDependencies(a));
		Assert.False(server.IsLoadedWithDependencies(b));
		Assert.DoesNotContain(events, e => e.Kind == AssetEventKind.LoadedWithDependencies);
		Write("d.txt", "D");
		server.Reload("d.txt");
		UpdateUntil(app, () => server.IsLoadedWithDependencies(a) && server.IsLoadedWithDependencies(b));
		app.Update();
		Assert.Equal([a, b], events.Where(e => e.Kind == AssetEventKind.LoadedWithDependencies).Select(e => e.Handle).OrderBy(handle => handle.Index));
		Assert.False(server.IsLoadedWithDependencies(default(Handle<Note>)));
		server.Unload(a);
		Assert.False(server.IsLoadedWithDependencies(a));
	}

	// Programs of today have systems there, and ask for this in their tests.
	[Fact]
	public void TheServerIsAmbiguousOnlyWithWhatNamesIt()
	{
		var app = NewApp();
		app.AddSystem((Commands _) => { }).InStage(Stage.PreUpdate).Build();
		Assert.Empty(app.FindAmbiguities());
		app.AddSystem((Res<AssetServer> _) => { }).InStage(Stage.PreUpdate).Build();
		Assert.Single(app.FindAmbiguities());
	}

	[Fact]
	public void AnAssetThatFailsAtLastFails()
	{
		Write("a.kit", "3");
		var app = NewAppWithKits(finishFails: true);
		var kit = ServerOf(app).Load<Kit>("a.kit");
		app.Update();
		Assert.Equal("at last", ServerOf(app).GetLoadError(kit)!.Message);
	}

	// A loader may ask for the files that its own names.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ALoaderLoadsOthers(bool threads)
	{
		Write("a.txt", "A");
		Write("list.first", "a.txt");
		var app = NewApp(threads);
		var server = ServerOf(app);
		app.RegisterAssetLoader(path => new List<Handle<Note>> { server.Load<Note>(File.ReadAllText(path)) }, "first");
		var list = server.Load<List<Handle<Note>>>("list.first");
		UpdateUntil(app, () => app.GetResource<Assets<List<Handle<Note>>>>().TryGet(list, out var notes) && server.IsLoaded(notes[0]));
	}

	[Fact]
	public void ALaterLoaderAndALaterPluginCount()
	{
		Write("a.txt", "A");
		var app = new App(ThreadingMode.Single);
		app.RegisterAssetLoader(ReadNote, "txt");
		app.RegisterAssetLoader(_ => new Note { Text = "second" }, "TXT");
		app.AddPlugin(new AssetPlugin { FilePath = _folder });
		var a = ServerOf(app).Load<Note>("a.txt");
		app.Update();
		Assert.Equal("second", TextOf(app, a));
	}

	[Fact]
	public void TheFolderIsNotChangedUnderTheFiles()
	{
		var app = new App(ThreadingMode.Single);
		app.RegisterAssetLoader(ReadNote, "txt");
		ServerOf(app).Load<Note>("a.txt");
		Assert.Contains("'a.txt'", Assert.Throws<InvalidOperationException>(() => app.AddPlugin(new AssetPlugin { FilePath = _folder })).Message);
	}

	[Fact]
	public void TheFolderIsBesideTheProgramUnlessSet()
	{
		var app = new App(ThreadingMode.Single).SetErrorHandler((_, _) => { });
		app.RegisterAssetLoader(ReadNote, "txt");
		var a = ServerOf(app).Load<Note>("../a.txt");
		app.Update();
		Assert.Contains(Path.Combine(AppContext.BaseDirectory, "assets"), ServerOf(app).GetLoadError(a)!.Message);
	}

	[Fact]
	public void ManySystemsLoadAtOnce()
	{
		for (var i = 0; i < 100; i++)
			Write($"{i}.txt", $"{i}");
		for (var round = 0; round < 5; round++)
		{
			_read.Clear();
			var app = NewApp(threads: true);
			var server = ServerOf(app);
			var group = new AssetGroup();
			var handles = new Handle<Note>[8, 100];
			// Meanwhile the app goes on, and changes the assets.
			var threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
			{
				for (var i = 0; i < 100; i++)
					handles[t, i] = server.Load<Note>($"{(i + t * 13) % 100}.txt", group);
			})).ToArray();
			foreach (var thread in threads)
				thread.Start();
			List<Handle<Note>> own = [];
			for (var i = 0; i < 100; i++)
			{
				own.Add(NotesOf(app).Add(new() { Text = "own" }));
				if (i % 3 == 0)
				{
					NotesOf(app).Remove(own[0]);
					own.RemoveAt(0);
				}
				app.Update();
			}
			foreach (var thread in threads)
				thread.Join();
			UpdateUntil(app, () => group.IsDone);

			Assert.Equal((100, 100), (group.Count, group.Loaded));
			Assert.Equal(100, _read.Count);
			for (var t = 0; t < 8; t++)
				for (var i = 0; i < 100; i++)
					Assert.Equal($"{(i + t * 13) % 100}", TextOf(app, handles[t, i]));
			Assert.All(own, handle => Assert.Equal("own", TextOf(app, handle)));
			Assert.Equal(100 + own.Count, NotesOf(app).Count);
		}
	}

	[Fact]
	public void HandlesDoNotDependOnThreads()
	{
		for (var i = 0; i < 10; i++)
			Write($"{i}.txt", $"{i}");
		Handle<Note>[] Handles(bool threads)
		{
			var app = NewApp(threads);
			return [.. Enumerable.Range(0, 10).Select(i => ServerOf(app).Load<Note>($"{i}.txt"))];
		}
		Assert.Equal(Handles(false), Handles(true));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFrameInWhichNothingArrivesAllocatesNothing(bool threads)
	{
		Write("a.txt", "A");
		var app = NewApp(threads);
		var server = ServerOf(app);
		var group = new AssetGroup();
		var a = server.Load<Note>("a.txt", group);
		// As a loading screen, and who asks for the same file again and again.
		app.AddSystem((Res<AssetServer> assets, EventReader<AssetLoadedEvent<Note>> loaded) =>
		{
			foreach (var _ in loaded) { }
			assets.Value.Load<Note>("a.txt");
			_ = assets.Value.GetLoadState(a) == LoadState.Loaded && group.IsDone && group.Count == 1;
		}).InStage(Stage.Update).Build();
		UpdateUntil(app, () => group.IsDone);
		for (var i = 0; i < 50; i++)
			app.Update();

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	// Neither its thread nor what it has read keeps the app.
	[Fact]
	public void AnAppThatIsDroppedWhileItLoadsIsFreed()
	{
		for (var i = 0; i < 20; i++)
			Write($"{i}.txt", $"{i}");
		var app = LoadAndDrop();
		for (var i = 0; i < 100 && app.IsAlive; i++)
		{
			Thread.Sleep(10);
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
		Assert.False(app.IsAlive);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private WeakReference LoadAndDrop()
	{
		var app = NewApp(threads: true);
		for (var i = 0; i < 20; i++)
			ServerOf(app).Load<Note>($"{i}.txt");
		app.Update();
		return new(app);
	}
}
