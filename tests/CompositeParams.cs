using TinyEcs.Bevy;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class CompositeParamTests
{
	private struct Mark { public int Value; }
	private struct Trigger { public int Value; }

	private sealed class Inner : CompositeSystemParam
	{
		public readonly Commands Commands;
		public Inner() => Commands = Add(new Commands());
	}

	private sealed class Outer : CompositeSystemParam
	{
		public readonly Inner Inner;
		public readonly Commands Commands;

		public Outer()
		{
			Inner = Add(new Inner());
			Commands = Add(new Commands());
		}
	}

	// As a user writes one without the base class.
	private sealed class ByHand : ISystemParam
	{
		public readonly Commands Commands = new();
		public void Initialize(App app) => Commands.Initialize(app);
		public void Fetch(App app) => Commands.Fetch(app);
		public SystemParamAccess GetAccess() => Commands.GetAccess();
	}

	private static void Spawn(Commands commands, int value) => commands.Spawn().Insert(new Mark { Value = value });

	private static List<int> Marks(App app)
	{
		var found = new List<int>();
		foreach (var (_, mark) in app.GetWorld().Query<Data<Mark>>())
			found.Add(mark.Ref.Value);
		return found;
	}

	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void CommandsInsideOfOtherParametersApply(ThreadingMode mode)
	{
		var app = new App(new World(), mode);
		app.AddSystem((Outer outer, ByHand byHand, Commands own) =>
		{
			Spawn(outer.Inner.Commands, 1);
			Spawn(outer.Commands, 2);
			Spawn(byHand.Commands, 3);
			Spawn(own, 4);
		}).InStage(Stage.Update).Build();
		app.AddSystem((Outer outer) => Spawn(outer.Commands, 5)).InStage(Stage.Update).Build();

		app.Update();
		Assert.Equal([1, 2, 3, 4, 5], Marks(app).Order());
		app.Update();
		Assert.Equal(10, Marks(app).Count);
	}

	[Fact]
	public void InObserversToo()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddObserver<OnInsert<Trigger>, Outer, ByHand, Commands>((trigger, outer, byHand, own) =>
		{
			Spawn(outer.Inner.Commands, 1);
			Spawn(byHand.Commands, 2);
			Spawn(own, 3);
		});
		app.AddSystem((Commands commands) => commands.Spawn()
			.Observe<OnInsert<Trigger>, Outer, ByHand, Commands>((trigger, outer, byHand, own) =>
			{
				Spawn(outer.Inner.Commands, 4);
				Spawn(outer.Commands, 5);
				Spawn(byHand.Commands, 6);
				Spawn(own, 7);
			})
			.Insert(new Trigger())).InStage(Stage.Startup).Build();

		app.Update();

		Assert.Equal([1, 2, 3, 4, 5, 6, 7], Marks(app).Order());
	}

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		var app = new App(new World(), ThreadingMode.Single);
		var entity = app.GetWorld().Entity().Set(new Mark());
		app.AddSystem((Outer outer) => outer.Inner.Commands.Entity(entity.ID).Insert(new Mark { Value = 1 })).InStage(Stage.Update).Build();
		for (var i = 0; i < 50; i++)
			app.Update();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 50; i++)
			app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
