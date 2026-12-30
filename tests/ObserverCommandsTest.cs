using Xunit;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

// Test events
public struct TestTriggerEvent { public int Value; }
public struct HelloEvent { public int Value; }

public class ObserverCommandsTests
{
	[Fact]
	public void ObserveWithCommandsExtensionMethodAutoAppliesCommands()
	{
		// This test verifies the fix for the user's issue:
		// commands.Spawn().Observe<On<Test>, Commands>((trigger, commands) => {
		//   commands.EmitTrigger(new Hello());
		// });
		//
		// Before the fix, the EmitTrigger was queued but never applied, so the
		// observer listening to Hello never fired.
		//
		// After the fix, Commands parameters are automatically applied after the
		// observer executes, so the trigger fires immediately.

		var app = new App();
		var testEventFired = false;
		var helloEventFired = false;
		ulong? spawnedEntityId = null;

		// Global observer listening for HelloEvent
		app.AddObserver<On<HelloEvent>>(trigger =>
		{
			helloEventFired = true;
			Assert.Equal(99, trigger.Event.Value);
		});

		// System that spawns entity with observer using Commands parameter
		app.AddSystem((Commands commands) =>
		{
			var entityCmd = commands.Spawn()
				.Observe<On<TestTriggerEvent>, Commands>((trigger, cmd) =>
				{
					testEventFired = true;
					// Commands parameter should auto-apply after this callback
					// This is the key fix - EmitTrigger is queued and then auto-applied
					cmd.EmitTrigger(new HelloEvent { Value = 99 });
				});

			spawnedEntityId = entityCmd.Id;
		})
		.InStage(Stage.Startup)
		.Label("spawn")
		.Build();

		// System to emit the trigger after entity is created
		app.AddSystem((Commands commands) =>
		{
			if (spawnedEntityId.HasValue)
			{
				// Emit trigger on the spawned entity
				commands.Entity(spawnedEntityId.Value)
					.EmitTrigger(new TestTriggerEvent { Value = 1 });
			}
		})
		.InStage(Stage.Startup)
		.After("spawn")
		.Build();

		app.Run();

		Assert.True(testEventFired, "Entity observer should have fired");
		Assert.True(helloEventFired, "Global observer should have fired - Commands.EmitTrigger was auto-applied");
	}

	[Fact]
	public void AnObserverCanEmitItsOwnTriggerThroughCommands()
	{
		var app = new App();
		var seen = new List<int>();
		app.AddObserver<On<HelloEvent>, Commands>((trigger, commands) =>
		{
			seen.Add(trigger.Event.Value);
			if (trigger.Event.Value < 3)
			{
				commands.EmitTrigger(new HelloEvent { Value = trigger.Event.Value + 1 });
				commands.EmitTrigger(new HelloEvent { Value = 10 });
			}
		});
		app.AddSystem((Commands commands) => commands.EmitTrigger(new HelloEvent { Value = 1 })).InStage(Stage.Startup).Build();

		app.Run();

		Assert.Equal([1, 2, 3, 10, 10], seen);
	}

	private struct Ping;

	[Fact]
	public void An_observer_may_add_another_one_for_the_same_trigger()
	{
		var app = new App(ThreadingMode.Single);
		var log = new List<string>();
		var entity = app.GetWorld().Entity().ID;
		app.AddObserver<On<Ping>, Commands>((_, commands) =>
		{
			log.Add("global");
			if (log.Count == 1)
			{
				app.AddObserver<On<Ping>>(_ => log.Add("new global"));
				commands.Entity(entity).Observe<On<Ping>>(_ => log.Add("new tied"));
			}
		});
		app.AddSystem((Commands commands) => commands.Entity(entity).Observe<On<Ping>, Commands>((_, inner) =>
		{
			log.Add("tied");
			if (!log.Contains("new tied 2") && log.Count < 4)
				inner.Entity(entity).Observe<On<Ping>>(_ => log.Add("new tied 2"));
		})).InStage(Stage.Startup).Build();
		app.AddSystem((Commands commands) => commands.Entity(entity).EmitTrigger(new Ping())).InStage(Stage.Update).Build();
		app.Update();
		Assert.DoesNotContain("new tied 2", log); // it was not there when the trigger was sent
		app.Update();
		Assert.Contains("new global", log);
		Assert.Contains("new tied", log);
		Assert.Contains("new tied 2", log);
	}
}
