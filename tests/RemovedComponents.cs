using TinyEcs.Bevy;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class RemovedComponentsTests
{
	private struct Health { public int Value; }
	private struct Other { public int Value; }
	private struct Marked;

	private static App NewApp(ThreadingMode mode = ThreadingMode.Single) => new(new World(), mode);

	private static List<ulong> Collect<T>(App app, Stage stage, Func<World, bool>? when = null) where T : struct
	{
		var seen = new List<ulong>();
		var system = app.AddSystem((RemovedComponents<T> removed) => seen.AddRange(removed.Read())).InStage(stage);
		if (when != null)
			system.RunIf(when);
		system.Build();
		return seen;
	}

	[Fact]
	public void ReportsRemovalsAndDespawnsOnce()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var seen = Collect<Health>(app, Stage.Update);
		var a = world.Entity().Set(new Health());
		var b = world.Entity().Set(new Health());
		var c = world.Entity().Set(new Health()).Set(new Other());
		app.Update();
		Assert.Empty(seen);

		a.Unset<Health>();
		b.Delete();
		c.Unset<Other>();
		world.Entity().Set(new Other()).Delete();
		app.Update();
		app.Update();

		Assert.Equal([a.ID, b.ID], seen);
	}

	[Fact]
	public void TagsAndChildrenCountToo()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var seen = Collect<Marked>(app, Stage.Update);
		var parent = world.Entity();
		var child = world.Entity().Add<Marked>();
		parent.AddChild(child);
		app.Update();

		parent.Delete();
		app.Update();

		Assert.Equal([child.ID], seen);
	}

	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void ALaterStageSeesItInTheSameFrameAndAnEarlierOneInTheNext(ThreadingMode mode)
	{
		var app = NewApp(mode);
		var world = app.GetWorld();
		var e = world.Entity().Set(new Health());
		var log = new List<string>();
		var frame = 0;
		app.AddSystem((RemovedComponents<Health> removed) => { if (removed.Count > 0) log.Add($"early {frame}"); }).InStage(Stage.PreUpdate).Build();
		app.AddSystem((Commands commands) => { if (frame == 1) commands.Entity(e.ID).Remove<Health>(); }).InStage(Stage.Update).Build();
		app.AddSystem((RemovedComponents<Health> removed) => { if (removed.Count > 0) log.Add($"late {frame}"); }).InStage(Stage.PostUpdate).Build();

		for (frame = 0; frame < 5; frame++)
			app.Update();

		Assert.Equal(["late 1", "early 2"], log);
	}

	// Bevy forgets after two frames.
	[Fact]
	public void AReaderThatDidNotRunForLongMissesNothing()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var on = false;
		var always = Collect<Health>(app, Stage.Update);
		var gated = Collect<Health>(app, Stage.Update, _ => on);
		var removed = new List<ulong>();

		for (var i = 0; i < 1000; i++)
		{
			var e = world.Entity().Set(new Health());
			app.Update();
			e.Delete();
			removed.Add(e.ID);
		}
		on = true;
		app.Update();
		app.Update();

		Assert.Equal(removed, always);
		Assert.Equal(removed, gated);
	}

	// Also before its first run: from when the system was added.
	[Fact]
	public void WhatIsRemovedBeforeTheFirstRunCounts()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var before = world.Entity().Set(new Health());
		before.Delete();
		var seen = Collect<Health>(app, Stage.Update);
		var nested = 0;
		app.AddSystem((Nested p) => nested += p.Removed.Count).InStage(Stage.Update).Build();
		var condition = 0;
		app.AddSystem(() => condition++).InStage(Stage.Update).RunIf((RemovedComponents<Health> r) => r.Count > 0).Build();
		var after = world.Entity().Set(new Health());
		after.Delete();

		app.Update();
		app.Update();

		Assert.Equal([after.ID], seen);
		Assert.Equal((1, 1), (nested, condition));
	}

	private sealed class Nested : CompositeSystemParam
	{
		public readonly RemovedComponents<Health> Removed;
		public Nested() => Removed = Add(new RemovedComponents<Health>());
	}

	[Fact]
	public void ASystemOnDemandAndAFixedOneHaveThemToo()
	{
		var app = NewApp();
		app.AddPlugin(new TimePlugin());
		var world = app.GetWorld();
		var asked = new List<ulong>();
		var id = app.RegisterSystem((RemovedComponents<Health> removed) => asked.AddRange(removed.Read()));
		var steps = Collect<Health>(app, Stage.FixedUpdate);
		var e = world.Entity().Set(new Health());
		app.Update();
		e.Unset<Health>();
		for (var i = 0; i < 5; i++)
			app.Update(); // the time stands: no step
		Assert.Empty(steps);

		app.GetResource<Time>().Frame = 0.05f;
		app.Update();
		app.RunSystem(id);
		app.RunSystem(id);

		Assert.Equal([e.ID], steps);
		Assert.Equal([e.ID], asked);
	}

	[Fact]
	public void TakenAwayAndGivenAgainIsReportedEachTime()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var seen = Collect<Health>(app, Stage.Update);
		var e = world.Entity().Set(new Health());
		e.Unset<Health>();
		e.Set(new Health());
		e.Unset<Health>();
		e.Set(new Health());

		app.Update();

		Assert.Equal([e.ID, e.ID], seen);
		Assert.True(e.Has<Health>());
	}

	// An observer that removes more while it is told of a removal.
	[Fact]
	public void RemovalsByObserversAreThereToo()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var other = world.Entity().Set(new Health());
		var e = world.Entity().Set(new Health());
		app.AddObserver<OnRemove<Health>>(t => { if (t.EntityId == e.ID) world.Delete(other.ID); });
		var seen = Collect<Health>(app, Stage.Update);

		e.Delete();
		app.Update();

		Assert.Equal(new[] { other.ID, e.ID }.Select(id => (ulong)id).Order(), seen.Order());
	}

	// Two that only look may run at the same time.
	[Fact]
	public void ReadersDoNotDisturbEachOther()
	{
		var app = NewApp(ThreadingMode.Multi);
		var world = app.GetWorld();
		var seen = Enumerable.Range(0, 8).Select(_ => Collect<Health>(app, Stage.Update)).ToList();
		var removed = new List<ulong>();
		var random = new Random(1);
		for (var frame = 0; frame < 200; frame++)
		{
			for (var i = random.Next(20); i > 0; i--)
			{
				var e = world.Entity().Set(new Health());
				e.Delete();
				removed.Add(e.ID);
			}
			app.Update();
		}
		Assert.All(seen, s => Assert.Equal(removed, s));
	}

	[Fact]
	public void NobodyAsksNothingIsKept()
	{
		var app = NewApp();
		var world = app.GetWorld();
		Collect<Health>(app, Stage.Update);
		app.Update();
		Assert.Equal(1, app.RemovalLogs);

		// Its reader is gone, so what it would have read is not kept for ever.
		RunOnce(app);
		GC.Collect();
		GC.WaitForPendingFinalizers();
		for (var i = 0; i < 10_000; i++)
			world.Entity().Set(new Other()).Delete();
		Assert.InRange(app.RemovalsOf<Other>().Capacity, 1, 1000);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static void RunOnce(App app) => app.RunSystemOnce((RemovedComponents<Other> removed) => Assert.Equal(0, removed.Count));

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var count = 0;
		app.AddSystem((RemovedComponents<Health> removed) => count += removed.Read().Length).InStage(Stage.Update).Build();
		var e = world.Entity();
		void Frames()
		{
			for (var i = 0; i < 100; i++)
			{
				for (var k = 0; k < 10; k++)
				{
					e.Set(new Health());
					e.Unset<Health>();
				}
				app.Update();
			}
		}
		Frames();

		var before = GC.GetAllocatedBytesForCurrentThread();
		Frames();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Equal(2000, count);
	}
}
