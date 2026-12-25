using System.Globalization;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class DiagnosticsTests
{
	private static DiagnosticMeasurement At(double seconds, double value) => new(TimeSpan.FromSeconds(seconds), value);

	private static App NewApp(ThreadingMode mode = ThreadingMode.Single) => new(new World(), mode);

	private static void Frame(App app, float seconds)
	{
		app.GetResource<Time>().Frame = seconds;
		app.Update();
	}

	[Fact]
	public void RemembersTheLastValues()
	{
		var d = new Diagnostic("a/b") { MaxHistoryLength = 3 };
		Assert.Equal((null, null, null, null, 0), (d.Value, d.Average, d.Smoothed, d.Duration, d.HistoryLength));

		for (var i = 1; i <= 5; i++)
			d.AddMeasurement(At(i, i * 10));

		Assert.Equal((50, 40, 3), (d.Value, d.Average, d.HistoryLength));
		Assert.Equal(TimeSpan.FromSeconds(2), d.Duration);
		Assert.Equal([30, 40, 50], Enumerable.Range(0, 3).Select(i => d[i].Value));
		Assert.Throws<ArgumentOutOfRangeException>(() => d[3]);

		d.ClearHistory();
		Assert.Equal((null, null, null, null, 0), (d.Value, d.Average, d.Smoothed, d.Duration, d.HistoryLength));
		d.AddMeasurement(At(9, 7));
		Assert.Equal((7, 7, 7), (d.Value, d.Average, d.Smoothed));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public void WithoutAHistoryOnlyTheLastValueIsKept(int length)
	{
		var d = new Diagnostic("count") { MaxHistoryLength = length, SmoothingFactor = 0 };
		d.AddMeasurement(At(1, 1));
		d.AddMeasurement(At(1, 5)); // at the same time
		Assert.Equal((5, 5, 5, 1), (d.Value, d.Average, d.Smoothed, d.HistoryLength));
	}

	[Fact]
	public void TheSmoothedValueFollowsByTheTimeThatPassed()
	{
		var d = new Diagnostic("x") { SmoothingFactor = 0.5 };
		d.AddMeasurement(At(1, 10));
		d.AddMeasurement(At(1.1, 20));
		Assert.Equal(12, d.Smoothed!.Value, 9);
		d.AddMeasurement(At(1.0, 1000)); // time that goes back counts as none
		Assert.Equal(12, d.Smoothed!.Value, 9);
		d.AddMeasurement(At(5, 30));
		Assert.Equal(30, d.Smoothed);
	}

	[Fact]
	public void WhatIsNoNumberSpoilsNothing()
	{
		var d = new Diagnostic("x") { MaxHistoryLength = 3 };
		d.AddMeasurement(At(1, double.NaN));
		Assert.Equal((null, null), (d.Average, d.Smoothed));
		d.AddMeasurement(At(2, 4));
		d.AddMeasurement(At(3, double.PositiveInfinity));
		Assert.Equal((double.PositiveInfinity, 4, 4), (d.Value, d.Average, d.Smoothed));
		d.AddMeasurement(At(4, 6));
		d.AddMeasurement(At(5, 8));
		d.AddMeasurement(At(6, 10));
		Assert.Equal((10, 8, 10), (d.Value, d.Average, d.Smoothed));
	}

	[Theory]
	[InlineData("")]
	[InlineData("/a")]
	[InlineData("a/")]
	[InlineData("a//b")]
	public void APathHasNoEmptyParts(string path) => Assert.Throws<ArgumentException>(() => new Diagnostic(path));

	[Fact]
	public void TheStoreTakesWhatIsWanted()
	{
		var app = NewApp();
		app.RegisterDiagnostic(new("game/enemies") { Suffix = "x" }).RegisterDiagnostic(new("other"));
		app.AddSystem((ResMut<DiagnosticsStore> store) =>
		{
			store.Value.AddMeasurement("game/enemies", 3);
			store.Value.AddMeasurement("nobody asked", 3);
		}).InStage(Stage.Update).Build();
		app.Update();
		var store = app.GetResource<DiagnosticsStore>();
		store.Get("game/enemies")!.IsEnabled = false;
		app.Update();

		Assert.Equal(1, store.Get("game/enemies")!.HistoryLength);
		Assert.Null(store.Get("nobody asked"));
		Assert.Equal(["game/enemies", "other"], store.All.Select(d => d.Path));
		// One of the same path takes its place.
		app.RegisterDiagnostic(new("game/enemies"));
		Assert.Null(store.Get("game/enemies")!.Value);
		Assert.Equal(2, store.All.Count);
	}

	[Fact]
	public void FramesAreMeasuredAlsoWhileTheGameIsPaused()
	{
		var app = NewApp();
		app.AddPlugin(new FrameTimeDiagnosticsPlugin { MaxHistoryLength = 2 });
		var store = app.GetResource<DiagnosticsStore>();
		Frame(app, 0); // no time, no rate
		Assert.Null(store.Get(FrameTimeDiagnosticsPlugin.Fps)!.Value);

		app.GetResource<Time.Virtual>().Pause();
		Frame(app, 0.5f);
		Frame(app, 0.02f);
		Frame(app, 0.01f);

		Assert.Equal(100, store.Get(FrameTimeDiagnosticsPlugin.Fps)!.Value!.Value, 3);
		Assert.Equal(75, store.Get(FrameTimeDiagnosticsPlugin.Fps)!.Average!.Value, 3);
		Assert.Equal(15, store.Get(FrameTimeDiagnosticsPlugin.FrameTime)!.Average!.Value, 3);
		Assert.Equal(app.GetWorld().FrameCount, store.Get(FrameTimeDiagnosticsPlugin.FrameCount)!.Value);
	}

	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void EntitiesAreCountedWithoutThoseOfTheEcs(ThreadingMode mode)
	{
		var app = NewApp(mode);
		app.AddPlugin(new EntityCountDiagnosticsPlugin());
		// What makes entities for component types.
		app.AddObserver<OnRemove<Position>>(_ => { });
		app.AddSystem((RemovedComponents<Position> _) => { }).InStage(Stage.Update).Build();
		var world = app.GetWorld();
		var e = world.Entity().Set(new Position());
		world.Entity();
		app.Update();
		var count = app.GetResource<DiagnosticsStore>().Get(EntityCountDiagnosticsPlugin.EntityCount)!;
		Assert.Equal(2, count.Value);

		e.Delete();
		app.Update();
		Assert.Equal(1, count.Value);
	}

	private struct Position { public int X; }

	[Fact]
	public void TheLogComesOnceASecondInAnyCulture()
	{
		var culture = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo("it-IT");
		try
		{
			var app = NewApp();
			var lines = new List<string>();
			app.AddPlugin(new LogDiagnosticsPlugin { WriteLine = lines.Add });
			app.RegisterDiagnostic(new("time") { Suffix = "ms" });
			app.RegisterDiagnostic(new("much longer") { MaxHistoryLength = 0 });
			app.RegisterDiagnostic(new("nothing yet"));
			app.RegisterDiagnostic(new("off") { IsEnabled = false });
			var store = app.GetResource<DiagnosticsStore>();
			store.AddMeasurement("time", 1.5, TimeSpan.Zero);
			store.AddMeasurement("time", 2.5, TimeSpan.FromSeconds(1));
			store.AddMeasurement("much longer", 1234567);

			Frame(app, 0.6f);
			Assert.Empty(lines);
			Frame(app, 0.6f);
			Assert.Equal(["time       :    2.500000ms (avg 2.000000ms)", "much longer: 1234567.000000"], lines);
			Frame(app, 0.6f);
			Assert.Equal(2, lines.Count);

			app.GetResource<LogDiagnosticsState>().Filter = ["time", "unknown"];
			lines.Clear();
			Frame(app, 0.6f);
			Assert.Equal(["time:    2.500000ms (avg 2.000000ms)"], lines);
		}
		finally
		{
			CultureInfo.CurrentCulture = culture;
		}
	}

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		var app = NewApp();
		app.AddPlugin(new FrameTimeDiagnosticsPlugin());
		app.AddPlugin(new EntityCountDiagnosticsPlugin());
		app.AddPlugin(new LogDiagnosticsPlugin { WaitDuration = TimeSpan.FromHours(1) });
		for (var i = 0; i < 200; i++)
			Frame(app, 0.01f);
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 200; i++)
			Frame(app, 0.01f);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
