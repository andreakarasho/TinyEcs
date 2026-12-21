using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class DespawnOnExitTests
	{
		private enum Screen { Menu, Game }
		private struct Tag { public int Value; }

		private static void GoTo(App app, Screen next)
		{
			app.QueueState(next);
			app.Update();
		}

		// No OnEnter / OnExit system: the component works on its own.
		[Fact]
		public void EntitiesOfTheStateGoWithTheirChildrenAndTheOthersStay()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddState(Screen.Menu);
			var world = app.GetWorld();
			var menu = world.Entity().Set(new DespawnOnExit<Screen>(Screen.Menu));
			var child = world.Entity();
			menu.AddChild(child);
			var game = world.Entity().Set(new DespawnOnExit<Screen>(Screen.Game));
			var free = world.Entity();
			app.Update();
			Assert.True(world.Exists(menu.ID));

			GoTo(app, Screen.Game);
			Assert.False(world.Exists(menu.ID));
			Assert.False(world.Exists(child.ID));
			Assert.True(world.Exists(game.ID));

			GoTo(app, Screen.Menu);
			Assert.False(world.Exists(game.ID));
			Assert.True(world.Exists(free.ID));
		}

		[Fact]
		public void OnExitSystemsStillSeeThemAndOnEnterSystemsDoNot()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddState(Screen.Menu);
			int onExit = -1, onEnter = -1;
			app.AddSystem((Commands c) => c.Spawn().Insert(new Tag()).Insert(new DespawnOnExit<Screen>(Screen.Menu)))
				.InStage(Stage.Startup).Build();
			app.AddSystem((Query<Data<Tag>> q) => onExit = q.Count()).OnExit(Screen.Menu).Build();
			app.AddSystem((Query<Data<Tag>> q) => onEnter = q.Count()).OnEnter(Screen.Game).Build();
			app.Update();

			GoTo(app, Screen.Game);
			Assert.Equal((1, 0), (onExit, onEnter));
		}
	}
}
