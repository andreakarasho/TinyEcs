using System.Linq;
using TinyEcs.Bevy;

namespace TinyEcs.Tests
{
	// A handler changes the entity it is told about: what the caller read before may be wrong after it.
	public class HandlerChangesTests
	{
		private struct A { public int Value; }
		private struct B { public int Value; }
		private struct C { public int Value; }

		public enum Told { Remove, Add, Insert, Overwrite, Replace }
		public enum Does { Adds, RemovesAnother, RemovesTheSame, Deletes, DeletesAndSpawns }

		public static TheoryData<Told, Does, bool, bool> All()
		{
			var data = new TheoryData<Told, Does, bool, bool>();
			foreach (var told in Enum.GetValues<Told>())
				foreach (var does in Enum.GetValues<Does>())
					foreach (var observer in new[] { false, true })
						foreach (var deferred in new[] { false, true })
							data.Add(told, does, observer, deferred);
			return data;
		}

		[Theory]
		[MemberData(nameof(All))]
		public void AHandlerChangesTheEntityItIsToldAbout(Told told, Does does, bool observer, bool deferred)
		{
			var world = new World();
			var app = new App(world, ThreadingMode.Single);
			ulong Spawn(int value, bool withA)
			{
				ulong id = world.Entity();
				world.Set(id, new B { Value = value + 1 });
				if (withA)
					world.Set(id, new A { Value = value });
				return id;
			}
			var hadA = told is not (Told.Add or Told.Insert);
			// Others before and after it, in the tables it comes from and goes to.
			var others = new List<(ulong Id, int Value, bool A)>();
			void Others()
			{
				foreach (var withA in new[] { true, false })
					others.Add((Spawn(others.Count * 10 + 100, withA), others.Count * 10 + 100, withA));
			}
			Others();
			var id = Spawn(1, hadA);
			Others();

			var calls = 0;
			void Handle(World w, ulong entity)
			{
				if (entity != id)
					return;
				Assert.True(++calls < 50, "without end");
				switch (does)
				{
					case Does.Adds: w.Set(id, new C { Value = 3 }); break;
					case Does.RemovesAnother: w.Unset<B>(id); break;
					case Does.RemovesTheSame: w.Unset<A>(id); break;
					default:
						if (w.Exists(id))
							w.Delete(id);
						// Takes the id and the row that became free.
						if (does == Does.DeletesAndSpawns)
							w.Set(w.Entity(), new A { Value = 77 });
						break;
				}
			}

			if (observer)
			{
				switch (told)
				{
					case Told.Remove: app.AddObserver<OnRemove<A>>(t => Handle(world, t.EntityId)); break;
					case Told.Add: app.AddObserver<OnAdd<A>>(t => Handle(world, t.EntityId)); break;
					case Told.Replace: app.AddObserver<OnReplace<A>>(t => Handle(world, t.EntityId)); break;
					default: app.AddObserver<OnInsert<A>>(t => Handle(world, t.EntityId)); break;
				}
			}
			else
			{
				ulong a = world.Component<A>().ID;
				void Hook(World w, ulong entity, ComponentInfo component)
				{
					if (component.ID == a)
						Handle(w, entity);
				}
				switch (told)
				{
					case Told.Remove: world.OnComponentUnset += Hook; break;
					case Told.Add: world.OnComponentAdded += Hook; break;
					case Told.Replace: world.OnComponentReplaced += Hook; break;
					default: world.OnComponentSet += Hook; break;
				}
			}

			if (deferred)
				world.BeginDeferred();
			if (told == Told.Remove)
				world.Unset<A>(id);
			else
				world.Set(id, new A { Value = 9 });
			if (deferred)
				world.EndDeferred();
			app.Update();

			Assert.True(calls > 0);
			if (does is Does.Deletes or Does.DeletesAndSpawns)
				Assert.False(world.Exists(id));
			else
			{
				Assert.Equal(told != Told.Remove && does != Does.RemovesTheSame ? 9 : null, Read<A>(world, id, c => c.Value));
				Assert.Equal(does == Does.RemovesAnother ? null : 2, Read<B>(world, id, c => c.Value));
				Assert.Equal(does == Does.Adds ? 3 : null, Read<C>(world, id, c => c.Value));
			}
			foreach (var (other, value, withA) in others)
			{
				Assert.Equal(withA ? value : null, Read<A>(world, other, c => c.Value));
				Assert.Equal(value + 1, Read<B>(world, other, c => c.Value));
			}

			// The tables say the same as the entities.
			var alive = others.Select(o => o.Id).Append(id).Where(world.Exists).ToList();
			Assert.Equal(alive.Count(world.Has<B>), world.QueryBuilder().With<B>().Build().Count());
			Assert.Equal(alive.Count(world.Has<A>) + (does == Does.DeletesAndSpawns ? calls : 0), world.QueryBuilder().With<A>().Build().Count());
		}

		private static int? Read<T>(World world, ulong id, Func<T, int> value) where T : struct
			=> world.Has<T>(id) ? value(world.Get<T>(id)) : null;

		[Fact]
		public void EveryComponentOfADeletedEntityIsToldRemovedOnce()
		{
			foreach (var does in new[] { "nothing", "add", "remove", "set", "delete", "unset" })
			{
				using var world = new World();
				ulong a = world.Component<A>().ID, b = world.Component<B>().ID, c = world.Component<C>().ID, id = world.Entity();
				world.Set(id, new A());
				world.Set(id, new B());
				var log = new List<ulong>();
				world.OnComponentUnset += (w, entity, component) =>
				{
					log.Add(component.ID);
					Assert.True(log.Count < 50, "without end");
					switch (does)
					{
						case "add": w.Set(id, new C()); break;
						case "remove": w.Unset<A>(id); w.Unset<B>(id); break;
						case "set": w.Set(id, new A()); break;
						case "delete" or "unset": w.Delete(id); break;
					}
				};
				if (does == "unset")
					world.Unset<A>(id);
				else
					world.Delete(id);
				Assert.False(world.Exists(id));
				Assert.Equal(does == "add" ? new[] { a, b, c } : [a, b], log.Order());
			}
		}

		[Fact]
		public void AnOnReplaceObserverDeletesWhatLosesTheComponent()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var world = app.GetWorld();
			ulong id = world.Entity();
			world.Set(id, new A { Value = 5 });
			var log = new List<string>();
			app.AddObserver<OnReplace<A>>(t => { log.Add($"replace {t.Component.Value}"); world.Delete(t.EntityId); });
			app.AddObserver<OnRemove<A>>(t => log.Add($"remove {t.Component.Value}"));
			world.Unset<A>(id);
			Assert.False(world.Exists(id));
			Assert.Equal(["replace 5", "remove 5"], log);
		}

		[Fact]
		public void OnRemoveHasWhatAnOnReplaceObserverWrote()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var world = app.GetWorld();
			ulong id = world.Entity();
			world.Set(id, new A { Value = 1 });
			var removed = 0;
			var written = false;
			app.AddObserver<OnReplace<A>>(_ =>
			{
				if (!written)
				{
					written = true;
					world.Set(id, new A { Value = 2 });
				}
			});
			app.AddObserver<OnRemove<A>>(t => removed = t.Component.Value);
			world.Unset<A>(id);
			Assert.Equal(2, removed);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ASetIsNotToldWhenAHandlerTookTheComponentAway(bool overwrite)
		{
			using var world = new World();
			ulong id = world.Entity();
			if (overwrite)
				world.Set(id, new A());
			world.OnComponentAdded += (w, _, _) => w.Unset<A>(id);
			world.OnComponentReplaced += (w, _, _) => w.Unset<A>(id);
			world.OnComponentSet += (_, _, _) => Assert.Fail("told");
			world.Set(id, new A());
			Assert.False(world.Has<A>(id));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AChildKeepsItsParentWhenTheNewLinkIsRefused(bool deadParent)
		{
			using var world = new World();
			ulong parent = world.Entity(), child = world.Entity(), dead = world.Entity();
			world.AddChild(parent, child);
			world.Delete(dead);
			Assert.ThrowsAny<Exception>(() => world.AddChild(deadParent ? dead : child, deadParent ? child : dead));
			Assert.Equal(parent, (ulong)world.GetParent(child));
			Assert.Equal(parent, (ulong)world.Get<Parent>(child).Id);
			Assert.False(world.Has<Children>(child));
		}

		// Every time but the second, which writes what the first one left: only the last write is right.
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AHandlerLinksAgainWhileItsLinkIsWritten(bool ofParent)
		{
			using var world = new World();
			ulong child = world.Entity(), first = world.Entity(), other = world.Entity();
			var watched = ofParent ? world.Component<Parent>().ID : world.Component<Children>().ID;
			var calls = 0;
			world.OnComponentSet += (w, id, component) =>
			{
				if (component.ID != watched || id != (ofParent ? child : first) || ++calls is not (1 or 3))
					return;
				if (ofParent)
					w.AddChild(calls == 1 ? other : first, child);
				else
				{
					// A list of its own: the old one is empty and given up.
					w.RemoveChild(child);
					w.AddChild(first, child);
				}
			};
			world.AddChild(first, child);
			Assert.True(calls > 3);
			foreach (var id in new[] { child, first, other })
				CheckLinks(world, id, "written again");
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ObserversAreNotAskedToReadWhatAHandlerBeforeThemDeleted(bool overwrite)
		{
			var world = new World();
			ulong id = world.Entity();
			world.Set(id, new A { Value = 5 });
			void Handler(World w, ulong entity, ComponentInfo _)
			{
				if (entity == id && w.Exists(id))
					w.Delete(id);
			}
			world.OnComponentUnset += Handler;
			world.OnComponentReplaced += Handler;
			var app = new App(world, ThreadingMode.Single);
			app.AddObserver<OnReplace<A>>(_ => { });
			app.AddObserver<OnRemove<A>>(_ => { });
			if (overwrite)
				world.Set(id, new A { Value = 6 });
			else
				world.Unset<A>(id);
			app.Update();
			Assert.False(world.Exists(id));
		}

		// The same for the links of a hierarchy, whose handlers run while a mapper is at work.
		public enum Link { Parent, Children }

		[Theory]
		[InlineData(Link.Parent, "unlink")]
		[InlineData(Link.Parent, "move")]
		[InlineData(Link.Parent, "despawn")]
		[InlineData(Link.Parent, "answer")]
		[InlineData(Link.Children, "unlink")]
		[InlineData(Link.Children, "move")]
		[InlineData(Link.Children, "despawn")]
		[InlineData(Link.Children, "answer")]
		public void AHandlerOfALinkChangesTheHierarchy(Link link, string way)
		{
			// Each of what a handler can do, at each time a link is told of.
			for (var act = 0; act < 6; act++)
			{
				foreach (var removed in new[] { true, false })
				{
					using var world = new World();
					ulong parent = world.Entity(), other = world.Entity(), child = world.Entity(), sibling = world.Entity(), late = world.Entity();
					ulong watched = link == Link.Parent ? world.Component<Parent>().ID : world.Component<Children>().ID;
					if (way != "answer")
						world.AddChild(parent, child);
					if (act % 2 == 0)
						world.AddChild(parent, sibling);

					var done = false;
					void Handle(World w, ulong entity, ComponentInfo component)
					{
						if (done || component.ID != watched)
							return;
						done = true;
						switch (act)
						{
							case 0: if (w.Exists(child)) w.Delete(child); break;
							case 1: if (w.Exists(parent)) w.Delete(parent); break;
							case 2: if (w.Exists(parent)) w.AddChild(parent, late); break;
							case 3: if (w.Exists(child)) w.AddChild(other, child); break;
							case 4: w.RemoveChild(child); break;
							case 5: if (w.Exists(parent) && w.Exists(child)) w.AddChild(parent, child, 0); break;
						}
					}
					if (removed)
						world.OnComponentUnset += Handle;
					else
						world.OnComponentSet += Handle;

					switch (way)
					{
						case "unlink": world.RemoveChild(child); break;
						case "move": world.AddChild(other, child); break;
						case "despawn": world.Delete(parent); break;
						case "answer": world.AddChild(parent, child); break;
					}
					foreach (var id in new[] { parent, other, child, sibling, late })
						CheckLinks(world, id, $"{link} {way} {act} {removed}");
				}
			}
		}

		// The components, the mapper and the living agree.
		private static void CheckLinks(World world, ulong id, string at)
		{
			if (!world.Exists(id))
			{
				Assert.True(world.GetParent(id) == 0 && world.RelationshipEntityMapper.GetChildren(id) == null, at);
				return;
			}
			ulong parent = world.GetParent(id);
			Assert.True(parent == 0 ? !world.Has<Parent>(id) : world.Has<Parent>(id) && world.Get<Parent>(id).Id == parent, at + ": Parent");
			Assert.True(parent == 0 || world.Exists(parent) && world.RelationshipEntityMapper.GetChildren(parent)!.Count(c => c == id) == 1, at + ": the parent's list");
			var children = world.RelationshipEntityMapper.GetChildren(id);
			Assert.True(world.Has<Children>(id) == children is { Count: > 0 }, at + ": Children");
			if (children == null)
				return;
			var told = new List<ulong>();
			foreach (var child in world.Get<Children>(id))
				told.Add(child);
			Assert.True(told.SequenceEqual(children) && told.All(c => world.GetParent(c) == id), at + ": the children");
		}
	}
}
