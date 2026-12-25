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

	private App NewAppWithKits(bool finishFails = false)
	{
		var app = NewApp();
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
