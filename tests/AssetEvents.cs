using TinyEcs.Bevy;
using Stage = TinyEcs.Bevy.Stage;

namespace TinyEcs.Tests;

public class AssetEventsTests
{
	private sealed class Note;

	private static (App App, Assets<Note> Notes, List<AssetEvent<Note>> Seen) Start(bool assetsFirst = true)
	{
		var app = new App(ThreadingMode.Single);
		var notes = new Assets<Note>();
		List<AssetEvent<Note>> seen = [];
		if (assetsFirst)
			app.AddResource(notes);
		app.AddSystem((EventReader<AssetEvent<Note>> events) => seen.AddRange(events.AsSpan())).InStage(Stage.PostUpdate).Build();
		if (!assetsFirst)
			app.AddResource(notes);
		return (app, notes, seen);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void WhatHappensToAnAssetIsToldInOrder(bool assetsFirst)
	{
		var (app, notes, seen) = Start(assetsFirst);
		Handle<Note> a = default, b = default;
		app.AddSystem((ResMut<Assets<Note>> assets) =>
		{
			a = assets.Value.Add(new());
			b = assets.Value.Add(new());
			assets.Value.GetMut(a) = new();
			assets.Value.Remove(b);
			assets.Value.Remove(b);
		}).InStage(Stage.Startup).Build();
		app.Update();
		Assert.Equal([new(AssetEventKind.Added, a), new(AssetEventKind.Added, b), new(AssetEventKind.Modified, a), new(AssetEventKind.Removed, b)], seen);
		app.Update();
		Assert.Equal(4, seen.Count);
	}

	[Fact]
	public void WhoBeginsToReadGetsWhatIsThere()
	{
		var app = new App(ThreadingMode.Single);
		var notes = new Assets<Note>();
		app.AddResource(notes);
		var (a, b) = (notes.Add(new()), notes.Add(new()));
		notes.Remove(a);
		app.Update();
		Assert.False(notes.IsHeard);

		List<AssetEvent<Note>> first = [], second = [];
		app.AddSystem((EventReader<AssetEvent<Note>> events) => first.AddRange(events.AsSpan())).InStage(Stage.PostUpdate).Build();
		app.AddSystem((EventReader<AssetEvent<Note>> events) => second.AddRange(events.AsSpan())).InStage(Stage.PostUpdate).Build();
		Assert.True(notes.IsHeard);
		app.Update();
		app.Update();
		Assert.Equal([new(AssetEventKind.Added, b)], first);
		Assert.Equal(first, second);
	}

	[Fact]
	public void AnObserverHearsThemToo()
	{
		var app = new App(ThreadingMode.Single);
		var notes = new Assets<Note>();
		app.AddResource(notes);
		List<AssetEvent<Note>> seen = [];
		app.RegisterGlobalObserver<AssetEvent<Note>>(seen.Add);
		var a = notes.Add(new());
		app.Update();
		Assert.Equal([new(AssetEventKind.Added, a)], seen);
	}

	// The renderer takes its changes in its own way.
	[Fact]
	public void TheEventsLeaveTheChangesAsTheyAre()
	{
		var (app, notes, _) = Start();
		var a = notes.Add(new());
		app.Update();
		List<Handle<Note>> changed = [], removed = [];
		notes.DrainChanges(changed, removed);
		Assert.Equal([a], changed);
		notes.GetMut(a);
		app.Update();
		notes.DrainChanges(changed, removed);
		Assert.Equal([a], changed);
	}

	[Fact]
	public void AFrameWithChangesAllocatesNothing()
	{
		var (app, notes, seen) = Start();
		var a = notes.Add(new());
		seen.Capacity = 1000;
		app.AddSystem((ResMut<Assets<Note>> assets) => assets.Value.GetMut(a)).InStage(Stage.Update).Build();
		for (var i = 0; i < 50; i++)
			app.Update();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Equal(151, seen.Count);
	}
}
