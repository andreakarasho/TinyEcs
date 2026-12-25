using TinyEcs.Bevy;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class OnDemandSystemTests
{
	private struct Health { public int Value; }
	private sealed class Log { public readonly List<string> Lines = []; }

	private static App NewApp(ThreadingMode mode = ThreadingMode.Single)
	{
		var app = new App(new World(), mode);
		app.AddResource(new Log());
		return app;
	}

	[Fact]
	public void RunsOnlyWhenAskedAndKeepsItsLocals()
	{
		var app = NewApp();
		var id = app.RegisterSystem((Local<int> runs, ResMut<Log> log) => log.Value.Lines.Add($"{++runs.Value}"));
		app.Update();
		Assert.Empty(app.GetResource<Log>().Lines);

		app.RunSystem(id);
		app.RunSystem(id);
		Assert.Equal(["1", "2"], app.GetResource<Log>().Lines);
	}

	[Fact]
	public void TakesAnInput()
	{
		var app = NewApp();
		var entity = app.GetWorld().Entity().Set(new Health { Value = 10 });
		var hurt = app.RegisterSystem((In<int> damage, Query<Data<Health>> all) =>
		{
			foreach (var (_, health) in all)
				health.Ref.Value -= damage.Value;
		});
		var alone = 0;
		var only = app.RegisterSystem((In<int> value) => alone = value.Value);

		app.RunSystemWith(hurt, 3);
		app.RunSystemWith(only, 5);

		Assert.Equal(7, entity.Get<Health>().Value);
		Assert.Equal(5, alone);
	}

	[Fact]
	public void ItsCommandsAndObserversAreDoneWhenRunSystemReturns()
	{
		var app = NewApp();
		app.AddObserver<OnAdd<Health>, ResMut<Log>>((t, log) => log.Value.Lines.Add($"added {t.Component.Value}"));
		var spawn = app.RegisterSystem((Commands commands) => commands.Spawn().Insert(new Health { Value = 4 }));

		app.RunSystem(spawn);

		Assert.Equal(["added 4"], app.GetResource<Log>().Lines);
	}

	// The world is locked while a stage runs: what the caller queued is there only after it.
	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void FromCommandsItSeesWhatWasQueuedBeforeInTheSameStage(ThreadingMode mode)
	{
		var app = NewApp(mode);
		var seen = new List<int>();
		var count = app.RegisterSystem((In<string> _, Query<Data<Health>> all) => seen.Add(all.Count()));
		app.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Health());
			commands.RunSystemWith(count, "x");
			Assert.Empty(seen);
		}).InStage(Stage.Update).Build();
		var later = -1;
		app.AddSystem(() => later = seen.Count).InStage(Stage.PostUpdate).Build();

		app.Update();

		Assert.Equal([1], seen);
		Assert.Equal(1, later);
	}

	[Fact]
	public void QueuedRunsKeepTheirOrderAndInputsAndSeeTheCommandsOfTheOneBefore()
	{
		var app = NewApp();
		var add = app.RegisterSystem((In<int> n, Commands commands, Query<Data<Health>> all, ResMut<Log> log) =>
		{
			log.Value.Lines.Add($"{n.Value}: {all.Count()}");
			commands.Spawn().Insert(new Health());
		});
		var plain = app.RegisterSystem((ResMut<Log> log) => log.Value.Lines.Add("plain"));
		app.AddSystem((Commands commands) =>
		{
			commands.RunSystemWith(add, 1);
			commands.RunSystem(plain);
			commands.RunSystemWith(add, 2);
		}).InStage(Stage.Startup).Build();

		app.Update();

		Assert.Equal(["1: 0", "plain", "2: 1"], app.GetResource<Log>().Lines);
	}

	[Fact]
	public void OneCanAskForAnotherAndForItself()
	{
		var app = NewApp();
		SystemId<int> down = default;
		down = app.RegisterSystem((In<int> n, Commands commands, ResMut<Log> log) =>
		{
			log.Value.Lines.Add($"{n.Value}");
			if (n.Value > 0)
				commands.RunSystemWith(down, n.Value - 1);
		});

		app.RunSystemWith(down, 2);

		Assert.Equal(["2", "1", "0"], app.GetResource<Log>().Lines);
	}

	[Fact]
	public void ASyncPointRunsThem()
	{
		var app = NewApp();
		var id = app.RegisterSystem((ResMut<Log> log) => log.Value.Lines.Add("asked"));
		app.AddSystem((Commands commands) => commands.RunSystem(id)).InStage(Stage.Update).Build();
		app.AddSystem(new ApplyDeferred()).InStage(Stage.Update).Chain().Build();
		app.AddSystem((ResMut<Log> log) => log.Value.Lines.Add("after")).InStage(Stage.Update).Chain().Build();

		app.Update();

		Assert.Equal(["asked", "after"], app.GetResource<Log>().Lines);
	}

	private enum Screen { Menu, Game }

	[Fact]
	public void StateSystemsAndObserversCanAskToo()
	{
		var app = NewApp();
		var id = app.RegisterSystem((In<string> from, Query<Data<Health>> all, ResMut<Log> log) => log.Value.Lines.Add($"{from.Value} {all.Count()}"));
		app.AddState(Screen.Menu);
		app.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Health());
			commands.RunSystemWith(id, "enter");
		}).OnEnter(Screen.Game).Build();
		app.AddObserver<OnAdd<Health>, Commands>((_, commands) => commands.RunSystemWith(id, "observer"));
		app.Update();

		app.SetState(Screen.Game);
		app.Update();

		Assert.Equal(["enter 1", "observer 1"], app.GetResource<Log>().Lines.Order());
	}

	// A new system has seen nothing yet: all that is there is new to it. What it has seen is not.
	[Fact]
	public void ChangeDetectionGoesFromRunToRun()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var first = world.Entity().Set(new Health { Value = 1 });
		app.Update();
		var seen = new List<int>();
		var id = app.RegisterSystem((Query<Data<Health>, Changed<Health>> changed) =>
		{
			var count = 0;
			foreach (var _ in changed)
				count++;
			seen.Add(count);
		});

		app.RunSystem(id);
		app.Update();
		app.RunSystem(id);
		first.Set(new Health { Value = 2 });
		app.Update();
		app.RunSystem(id);

		Assert.Equal([1, 0, 1], seen);
	}

	[Fact]
	public void RunSystemOnceNeedsNoRegistration()
	{
		var app = NewApp();
		app.GetWorld().Entity().Set(new Health());
		var count = 0;

		app.RunSystemOnce((Query<Data<Health>> all) => count = all.Count());
		app.RunSystemOnce((Commands commands) => commands.Spawn().Insert(new Health()));
		app.RunSystemOnce(world => { foreach (var _ in world.Query<Data<Health>>()) count++; });
		app.RunSystemOnce(() => count *= 10);

		Assert.Equal(30, count);
	}

	[Fact]
	public void FromInsideTheAppOnlyCommandsCanAsk()
	{
		var app = NewApp();
		var id = app.RegisterSystem(() => { });
		app.AddSystem(() => app.RunSystem(id)).InStage(Stage.Update).Build();

		var error = Assert.Throws<InvalidOperationException>(app.Update);
		Assert.Contains("Commands.RunSystem", error.Message);
	}

	[Fact]
	public void AnIdThatIsNotRegisteredThrows()
	{
		var app = NewApp();
		var id = app.RegisterSystem(() => { });
		var of = app.RegisterSystem((In<int> _) => { });

		Assert.Throws<InvalidOperationException>(() => app.RunSystem(default));
		Assert.Throws<InvalidOperationException>(() => app.RunSystemWith(default, 1));
		Assert.Throws<InvalidOperationException>(() => NewApp().RunSystem(id));

		app.UnregisterSystem(id);
		app.UnregisterSystem(of);
		Assert.Throws<InvalidOperationException>(() => app.RunSystem(id));
		Assert.Throws<InvalidOperationException>(() => app.RunSystemWith(of, 1));
		Assert.Throws<InvalidOperationException>(() => app.UnregisterSystem(id));
	}

	[Fact]
	public void ErrorsGoToTheHandlerAndTheOthersStillRun()
	{
		var app = NewApp();
		var errors = new List<string>();
		app.SetErrorHandler((_, e) => errors.Add(e.Message));
		var bad = app.RegisterSystem((In<int> n) => { if (n.Value == 1) throw new Exception("bad"); });
		var gone = app.RegisterSystem(() => { });
		app.UnregisterSystem(gone);
		var good = app.RegisterSystem((ResMut<Log> log) => log.Value.Lines.Add("good"));
		app.AddSystem((Commands commands) =>
		{
			commands.RunSystemWith(bad, 1);
			commands.RunSystem(gone);
			commands.RunSystem(good);
		}).InStage(Stage.Startup).Build();

		app.Update();

		Assert.Equal(2, errors.Count);
		Assert.Equal("bad", errors[0]);
		Assert.Contains("not registered", errors[1]);
		Assert.Equal(["good"], app.GetResource<Log>().Lines);
	}

	// Without a handler the frame ends with the exception. What else was asked for runs in the next one, as the commands that were left.
	[Fact]
	public void WithoutAHandlerTheRestWaits()
	{
		var app = NewApp();
		var bad = app.RegisterSystem((In<int> _) => throw new Exception("bad"));
		var good = app.RegisterSystem((In<int> n, ResMut<Log> log) => log.Value.Lines.Add($"{n.Value}"));
		app.AddSystem((Commands commands) =>
		{
			commands.RunSystemWith(bad, 0);
			commands.RunSystemWith(good, 1);
		}).InStage(Stage.Startup).Build();

		Assert.Throws<Exception>(app.Update);
		app.Update();
		app.RunSystemWith(good, 2);

		Assert.Equal(["1", "2"], app.GetResource<Log>().Lines);
	}

	private readonly record struct Hit(int Damage);

	[Fact]
	public void ItSeesTheEventsSentBeforeItWasAskedFor()
	{
		var app = NewApp();
		var forward = app.RegisterSystem((EventReader<Hit> hits, EventWriter<string> names, ResMut<Log> log) =>
		{
			foreach (var hit in hits)
			{
				log.Value.Lines.Add($"{hit.Damage}");
				names.Send($"name {hit.Damage}");
			}
		});
		var next = app.RegisterSystem((EventReader<string> names, ResMut<Log> log) => log.Value.Lines.AddRange(names.Read()));
		var frame = 0;
		app.AddSystem((EventWriter<Hit> hits, Commands commands) =>
		{
			if (frame++ > 0)
				return;
			hits.Send(new(7));
			commands.RunSystem(forward);
			commands.RunSystem(next);
		}).InStage(Stage.Update).Build();

		app.Update();

		Assert.Equal(["7", "name 7"], app.GetResource<Log>().Lines);
	}

	[Fact]
	public void AnObserverOfADespawnOnExitCanAsk()
	{
		var app = NewApp();
		app.AddState(Screen.Menu);
		app.GetWorld().Entity().Set(new Health()).Set(new DespawnOnExit<Screen>(Screen.Menu));
		var id = app.RegisterSystem((ResMut<Log> log) => log.Value.Lines.Add("asked"));
		app.AddObserver<OnRemove<Health>, Commands>((_, commands) => commands.RunSystem(id));
		app.AddSystem((ResMut<Log> log) => log.Value.Lines.Add("enter")).OnEnter(Screen.Game).Build();
		app.Update();

		app.QueueState(Screen.Game);
		app.Update();

		Assert.Equal(["asked", "enter"], app.GetResource<Log>().Lines);
	}

	[Fact]
	public void WhatStartupAsksForRunsInStartup()
	{
		var app = NewApp();
		var id = app.RegisterSystem((ResMut<Log> log) => log.Value.Lines.Add("asked"));
		app.AddSystem((Commands commands) => commands.RunSystem(id)).InStage(Stage.Startup).Build();

		app.RunStartup();

		Assert.Equal(["asked"], app.GetResource<Log>().Lines);
	}

	private static void AskedForNow(ResMut<Log> _) => Thread.Sleep(2);

	[Fact]
	public void TheProfilerHasThem()
	{
		var app = NewApp();
		var report = new SystemProfileReport();
		app.AddResource(report);
		var profiler = app.GetResource<SystemProfiler>();
		profiler.Enabled = true;
		profiler.ReportIntervalSeconds = 0;
		profiler.SpikeThresholdMs = 0.001;
		var id = app.RegisterSystem<ResMut<Log>>(AskedForNow);
		var ask = true;
		app.AddSystem((Commands commands) =>
		{
			if (ask)
				commands.RunSystem(id);
		}).InStage(Stage.Update).Build();
		string Lines()
		{
			app.Update();
			var text = "";
			while (report.TryRead(out var line))
				text += line;
			return text;
		}

		const string name = $"{nameof(OnDemandSystemTests)}.{nameof(AskedForNow)}";
		Lines(); // begins the first window
		var both = Lines();
		Assert.Contains($"{name} [on demand]\n", both); // the table
		Assert.Contains($"{name}[on demand]=", both); // the slow frame, which comes after the table
		ask = false;
		Assert.DoesNotContain(name, Lines());
		ask = true;
		Assert.Contains($"{name} [on demand]\n", Lines());
	}

	[Fact]
	public void AWarmRunAllocatesNothing()
	{
		var app = NewApp();
		var sum = 0;
		var add = app.RegisterSystem((In<int> n, Query<Data<Health>> _) => sum += n.Value);
		app.AddSystem((Commands commands) =>
		{
			commands.RunSystemWith(add, 1);
			commands.RunSystemWith(add, 2);
		}).InStage(Stage.Update).Build();
		for (var i = 0; i < 50; i++)
			app.Update();

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 50; i++)
			app.Update();

		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Equal(300, sum);
	}
}
