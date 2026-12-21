using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class RequiredComponentsTests
	{
		private struct A { public int V; }
		private struct B { public int V; }
		private struct C { public int V; }
		private struct Tag { }

		private static App NewApp() => new(new World(), ThreadingMode.Single);

		private static ulong Spawn(App app, System.Action<Commands, ulong> insert)
		{
			ulong id = 0;
			app.AddSystem((Commands c) =>
			{
				id = c.Spawn().Id;
				insert(c, id);
			}).InStage(Stage.Startup).Build();
			app.Update();
			return id;
		}

		[Fact]
		public void MissingIsAdded()
		{
			var app = NewApp().RequireComponent<A, B>(() => new B { V = 3 });
			var id = Spawn(app, (c, e) => c.Entity(e).Insert(new A { V = 1 }));
			Assert.Equal(3, app.GetWorld().Get<B>(id).V);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void PresentIsKept(bool requiredFirst)
		{
			var app = NewApp().RequireComponent<A, B>(() => new B { V = 3 });
			var id = Spawn(app, (c, e) =>
			{
				if (requiredFirst)
					c.Entity(e).Insert(new B { V = 9 }).Insert(new A());
				else
					c.Entity(e).Insert(new A()).Insert(new B { V = 9 });
			});
			Assert.Equal(9, app.GetWorld().Get<B>(id).V);
		}

		[Fact]
		public void InsertedByALaterSystemOfTheStageIsKept()
		{
			var app = NewApp().RequireComponent<A, B>(() => new B { V = 3 });
			ulong id = 0;
			app.AddSystem((Commands c) => { id = c.Spawn().Insert(new A()).Id; }).InStage(Stage.Update).Build();
			app.AddSystem((Commands c) => { c.Entity(id).Insert(new B { V = 9 }); }).InStage(Stage.Update).Chain().Build();
			app.Run();
			Assert.Equal(9, app.GetWorld().Get<B>(id).V);
		}

		[Fact]
		public void ChainsApply()
		{
			var app = NewApp().RequireComponent<A, B>().RequireComponent<B, C>(() => new C { V = 4 }).RequireComponent<C, Tag>();
			var id = Spawn(app, (c, e) => c.Entity(e).Insert(new A()));
			Assert.True(app.GetWorld().Has<B>(id));
			Assert.Equal(4, app.GetWorld().Get<C>(id).V);
			Assert.True(app.GetWorld().Has<Tag>(id));
		}

		[Fact]
		public void EntityDespawnedByAnEarlierObserverIsLeftAlone()
		{
			var app = NewApp();
			app.AddObserver<OnAdd<A>>(t => app.GetWorld().Delete(t.EntityId));
			app.RequireComponent<A, B>();
			var id = Spawn(app, (c, e) => c.Entity(e).Insert(new A()));
			Assert.False(app.GetWorld().Exists(id));
		}
	}
}
