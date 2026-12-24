using System.Numerics;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

public class AssetsTests
{
	[Fact]
	public void RemovedHandleIsDead()
	{
		var assets = new Assets<string>();
		var h = assets.Add("a");
		Assert.True(assets.Remove(h));
		var h2 = assets.Add("b");

		Assert.False(assets.TryGet(h, out _));
		Assert.True(assets.TryGet(h2, out var b));
		Assert.Equal("b", b);
		Assert.Equal(h.Index, h2.Index);
		Assert.NotEqual(h, h2);
		Assert.False(assets.Remove(h));
		Assert.Throws<KeyNotFoundException>(() => assets.GetMut(h));
		Assert.Equal(1, assets.Count);
	}

	[Fact]
	public void DefaultHandleIsNothing()
	{
		var assets = new Assets<string>();
		Assert.False(assets.TryGet(default, out _));
		var h = assets.Add("a");
		Assert.NotEqual(default, h);
		Assert.False(assets.TryGet(default, out _));
		Assert.False(assets.Remove(default));
		Assert.Throws<KeyNotFoundException>(() => assets.GetMut(default));
	}

	[Fact]
	public void GetMutWritesIntoTheStore()
	{
		var assets = new Assets<int>();
		var h = assets.Add(1);
		assets.GetMut(h) = 7;
		Assert.True(assets.TryGet(h, out var value));
		Assert.Equal(7, value);
	}

	[Fact]
	public void ChangesDrainOnce()
	{
		var assets = new Assets<string>();
		var third = assets.Add("c");
		List<Handle<string>> changed = [], removed = [];
		assets.DrainChanges(changed, removed);
		changed.Clear();

		var first = assets.Add("a");
		var second = assets.Add("b");
		assets.GetMut(first) = "a2";
		assets.GetMut(first) = "a3";
		assets.GetMut(second) = "b2";
		assets.Remove(third);

		assets.DrainChanges(changed, removed);
		Assert.Equal([first, second], changed);
		Assert.Equal([third], removed);

		changed.Clear();
		removed.Clear();
		assets.DrainChanges(changed, removed);
		Assert.Empty(changed);
		Assert.Empty(removed);

		assets.GetMut(first) = "a4";
		assets.DrainChanges(changed, removed);
		Assert.Equal([first], changed);
	}

	// As after a frame that was not drawn: the lists still have what it drained.
	[Fact]
	public void DrainIntoListsThatWereNotUsed()
	{
		var assets = new Assets<string>();
		Handle<string> removedLater = assets.Add("a"), changedLater = assets.Add("b"), kept = assets.Add("c");
		List<Handle<string>> changed = [], removed = [];
		assets.DrainChanges(changed, removed);

		assets.Remove(removedLater);
		var reused = assets.Add("d");
		assets.GetMut(changedLater) = "b2";
		assets.DrainChanges(changed, removed);
		Assert.Equal([kept, reused, changedLater], changed);
		Assert.Equal([removedLater], removed);
	}

	[Fact]
	public void AddedThenRemovedBeforeDrain()
	{
		var assets = new Assets<string>();
		var h = assets.Add("a");
		assets.Remove(h);
		var reused = assets.Add("b");
		List<Handle<string>> changed = [], removed = [];
		assets.DrainChanges(changed, removed);
		Assert.Equal([reused], changed);
		Assert.Equal([h], removed);
	}

	[Fact]
	public void VersionRisesWithEveryChange()
	{
		var assets = new Assets<string>();
		Assert.Equal(0ul, assets.Version(default));
		var h = assets.Add("a");
		var added = assets.Version(h);
		Assert.NotEqual(0ul, added);

		// Counts without a drain in between, and apart from it.
		assets.GetMut(h) = "b";
		assets.GetMut(h) = "c";
		Assert.Equal(added + 2, assets.Version(h));
		assets.DrainChanges([], []);
		assets.TryGet(h, out _);
		Assert.Equal(added + 2, assets.Version(h));

		// The slot's next asset does not repeat a version.
		assets.Remove(h);
		Assert.Equal(0ul, assets.Version(h));
		var next = assets.Add("d");
		Assert.Equal(h.Index, next.Index);
		Assert.True(assets.Version(next) > added + 2);
		Assert.Equal(0ul, assets.Version(h));
	}

	[Fact]
	public void DrainingAllocatesNothing()
	{
		var assets = new Assets<string>();
		var h = assets.Add("a");
		List<Handle<string>> changed = new(16), removed = new(16);
		long allocated = 0;
		for (var i = 0; i < 100; i++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			assets.GetMut(h) = "b";
			assets.DrainChanges(changed, removed);
			if (i > 0)
				allocated += GC.GetAllocatedBytesForCurrentThread() - before;
			changed.Clear();
		}
		Assert.Equal(0, allocated);
	}

	[Fact]
	public void AReservedHandleNamesNothingUntilItsAssetIsThere()
	{
		var assets = new Assets<string>();
		Handle<string> first = assets.Reserve(), second = assets.Reserve();
		var added = assets.Add("c");
		Assert.Equal(1, assets.Count);
		Assert.False(assets.TryGet(first, out _));
		Assert.False(assets.Remove(first));
		Assert.Equal(0ul, assets.Version(first));
		Assert.Throws<KeyNotFoundException>(() => assets.GetMut(second));
		List<Handle<string>> changed = [], removed = [];
		assets.DrainChanges(changed, removed);
		Assert.Equal([added], changed);

		// In any order.
		assets.Insert(second, "b");
		assets.Insert(first, "a");
		changed.Clear();
		assets.DrainChanges(changed, removed);
		Assert.Equal([second, first], changed);
		Assert.Empty(removed);
		Assert.True(assets.TryGet(first, out var a) && a == "a");
		Assert.Equal(3, assets.Count);
	}

	[Fact]
	public void AReleasedHandleIsDeadAndItsPlaceIsUsedAgain()
	{
		var assets = new Assets<string>();
		var released = assets.Reserve();
		assets.Release(released);
		var next = assets.Add("a");
		Assert.Equal((released.Index, released.Generation + 1), (next.Index, next.Generation));
		Assert.False(assets.TryGet(released, out _));

		// The last of all generations: 0 is left out, as default names nothing.
		assets = new();
		assets.Release(new(0, uint.MaxValue));
		Assert.Equal(1u, assets.Reserve().Generation);
	}

	[Fact]
	public void ChangesAreCountedAndRemovalsTold()
	{
		var assets = new Assets<string>();
		List<Handle<string>> told = [];
		assets.Removed = told.Add;
		var a = assets.Add("a");
		var added = assets.Changes;
		assets.GetMut(a) = "b";
		Assert.NotEqual(added, assets.Changes);
		var changed = assets.Changes;
		assets.Remove(a);
		Assert.NotEqual(changed, assets.Changes);
		assets.Remove(a);
		Assert.Equal([a], told);
	}

	[Fact]
	public void WindowDefaults()
	{
		var window = new Window();
		Assert.Equal("App", window.Title);
		Assert.Equal(new Vector2(1280, 720), window.LogicalSize);
		Assert.Equal(1f, window.ScaleFactor);
		Assert.Equal(PresentMode.AutoVsync, window.PresentMode);
		Assert.True(window.CursorVisible);
		Assert.Equal(WindowSystem.None, window.Handle.System);
	}

	[Fact]
	public void WindowPhysicalSizeIsScaledAndRounded()
	{
		var window = new Window { LogicalSize = new(101, 51), ScaleFactor = 1.5f };
		Assert.Equal((152, 77), window.PhysicalSize);
	}
}
