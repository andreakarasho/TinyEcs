using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class ObserverRunIfTests
	{
		private struct Hit { }
		private sealed class Paused { public bool Value; }
		private sealed class Count { public int Value; }

		private static App NewApp(out Paused paused, out Count count)
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddResource(paused = new Paused());
			app.AddResource(count = new Count());
			return app;
		}

		// The condition is asked at every trigger.
		private static void AssertFollows(App app, Paused paused, Count count, System.Action hit)
		{
			hit();
			Assert.Equal(1, count.Value);
			paused.Value = true;
			hit();
			Assert.Equal(1, count.Value);
			paused.Value = false;
			hit();
			Assert.Equal(2, count.Value);
		}

		[Fact]
		public void AGlobalObserverRunsOnlyWhileItsConditionHolds()
		{
			var app = NewApp(out var paused, out var count);
			app.AddObserver<On<Hit>>(_ => count.Value++, app.When((Res<Paused> p) => !p.Value.Value));
			AssertFollows(app, paused, count, () => app.GetWorld().EmitTrigger(1000, new Hit()));
		}

		[Fact]
		public void AGlobalObserverWithParametersRunsOnlyWhileItsConditionHolds()
		{
			var app = NewApp(out var paused, out var count);
			app.AddObserver<On<Hit>, ResMut<Count>>((_, c) => c.Value.Value++, app.When((Res<Paused> p) => !p.Value.Value));
			AssertFollows(app, paused, count, () => app.GetWorld().EmitTrigger(1000, new Hit()));
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void AnEntityObserverRunsOnlyWhileItsConditionHolds(bool parameters)
		{
			var app = NewApp(out var paused, out var count);
			var playing = app.When((Res<Paused> p) => !p.Value.Value);
			ulong id = 0;
			app.AddSystem((Commands c) =>
			{
				var e = c.Spawn();
				id = parameters
					? e.Observe<On<Hit>, ResMut<Count>>((_, n) => n.Value.Value++, playing).Id
					: e.Observe<On<Hit>>(_ => count.Value++, playing).Id;
			}).InStage(Stage.Startup).Build();
			app.Update();
			AssertFollows(app, paused, count, () => app.GetWorld().EmitTrigger(id, new Hit()));
		}
	}
}
